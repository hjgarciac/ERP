using System.Text.Json;
using Erp.BuildingBlocks.Messaging;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Application;

/// <summary>Lo que se llena al crear una conexión.</summary>
/// <param name="Secrets">Solo con el contrato propio.</param>
internal sealed record NewFiscalConnection(
    string Provider,
    FiscalEnvironment Environment,
    string Contract,
    IReadOnlyDictionary<string, string> Settings,
    IReadOnlyDictionary<string, string> Secrets);

/// <summary>Un proveedor y los <see cref="FiscalContracts"/> con los que la empresa puede usarlo.</summary>
internal sealed record OfferedFiscalProvider(FiscalProvider Provider, IReadOnlyList<string> Contracts);

/// <summary>Alta, prueba, activación y cierre de las conexiones fiscales de una empresa (ADR-0030).</summary>
internal sealed class FiscalConnections(
    IFiscalStore store,
    FiscalConnectionOpener opener,
    IFiscalSecretProtector protector,
    ILocalizationExtensions extensions,
    IIntegrationEventPublisher events,
    TimeProvider clock)
{
    private const int ValueMaxLength = 2000;

    /// <summary>Los proveedores del país de la empresa, solo con los ambientes y los contratos que puede usar.</summary>
    /// <returns><c>null</c> si la empresa no existe.</returns>
    public async Task<IReadOnlyList<OfferedFiscalProvider>?> ListProvidersAsync(Guid companyId, CancellationToken cancellationToken)
    {
        if (await extensions.FindCompanyAsync(companyId, cancellationToken) is not { } company)
        {
            return null;
        }

        if (company.Package is null)
        {
            return [];
        }

        var simulates = (await opener.CheckEnvironmentAsync(FiscalEnvironment.Simulated, cancellationToken)).IsSuccess;
        return
        [
            .. Adapter(company).Providers
                .Select(p => p with { Environments = [.. p.Environments.Where(e => simulates || e != FiscalEnvironment.Simulated)] })
                .Where(p => p.Environments.Count > 0)
                .Select(p => new OfferedFiscalProvider(p, opener.ContractsFor(p))),
        ];
    }

    public async Task<Result<CompanyFiscalConnection>> CreateAsync(
        Guid companyId, NewFiscalConnection data, CancellationToken cancellationToken)
    {
        if (await extensions.FindCompanyAsync(companyId, cancellationToken) is not { } company)
        {
            return Result.Failure<CompanyFiscalConnection>(FiscalErrors.CompanyNotFound);
        }

        if (company.Package is null || FiscalConnectionOpener.Find(Adapter(company), data.Provider, data.Environment) is not { } provider)
        {
            return Result.Failure<CompanyFiscalConnection>(FiscalErrors.ProviderUnknown);
        }

        if (data.Contract is not (FiscalContracts.Default or FiscalContracts.Own))
        {
            return Result.Failure<CompanyFiscalConnection>(FiscalErrors.ContractUnknown);
        }

        var allowed = await opener.CheckEnvironmentAsync(data.Environment, cancellationToken);
        var valid = allowed.IsFailure ? allowed : Validate(provider, data.Contract, data.Settings, data.Secrets);
        if (valid.IsFailure)
        {
            return Result.Failure<CompanyFiscalConnection>(valid.Error);
        }

        var connection = CompanyFiscalConnection.Create(
            companyId,
            company.Package.Code,
            provider.Code,
            data.Environment,
            data.Contract,
            JsonSerializer.Serialize(data.Settings),
            data.Secrets.Count == 0 ? null : protector.Protect(data.Secrets));
        store.Add(connection);
        await store.SaveAsync(cancellationToken);
        return Result.Success(connection);
    }

    /// <summary>Cambia los datos y las credenciales de una conexión.</summary>
    /// <param name="secrets">Solo las que cambian; las demás se conservan, porque nadie puede leerlas para repetirlas.</param>
    /// <param name="version">La que vio el usuario; <c>null</c> = la actual.</param>
    public Task<Result> ConfigureAsync(
        Guid id, IReadOnlyDictionary<string, string> settings, IReadOnlyDictionary<string, string> secrets, CancellationToken cancellationToken,
        uint? version = null) =>
        ChangeAsync(
            id,
            async (connection, ct) =>
            {
                if (await extensions.FindCompanyAsync(connection.CompanyId, ct) is not { } company ||
                    FiscalConnectionOpener.Find(Adapter(company), connection.Provider, connection.Environment) is not { } provider)
                {
                    return Result.Failure(FiscalErrors.ProviderUnknown);
                }

                if (version is { } seen)
                {
                    store.ExpectVersion(connection, seen);
                }

                var valid = Validate(provider, connection.Contract, settings, secrets);
                return valid.IsFailure ? valid : connection.Configure(JsonSerializer.Serialize(settings), Merge(connection.ProtectedSecrets, secrets));
            },
            cancellationToken);

    /// <summary>La prueba la hace el worker; el resultado queda en la conexión.</summary>
    public Task<Result> RequestTestAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(
            id,
            (connection, _) =>
            {
                if (connection.Status == FiscalConnectionStates.Closed)
                {
                    return Task.FromResult(Result.Failure(FiscalErrors.ConnectionClosed));
                }

                events.Publish(new FiscalConnectionTestRequested(connection.Id));
                return Task.FromResult(Result.Success());
            },
            cancellationToken);

    /// <summary>Habla con el proveedor: solo desde el worker.</summary>
    public async Task TestAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await store.FindConnectionAsync(id, cancellationToken) is not { } connection || connection.Status == FiscalConnectionStates.Closed ||
            await extensions.FindCompanyAsync(connection.CompanyId, cancellationToken) is not { } company)
        {
            return;
        }

        var adapter = Adapter(company);
        var opened = await opener.OpenAsync(connection, adapter, cancellationToken);
        var tested = opened.IsFailure ? Result.Failure(opened.Error) : await adapter.TestAsync(opened.Value, cancellationToken);
        connection.RecordTest(tested.IsFailure ? tested.Error.Code : null, clock.GetUtcNow());

        // Si los datos cambiaron mientras se probaba, este resultado ya no dice nada de ellos.
        await store.TrySaveAsync(cancellationToken);
    }

    /// <summary>Cierra la que estuviera activa. Sus documentos ya enviados se siguen consultando con ella.</summary>
    public Task<Result> ActivateAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(
            id,
            async (connection, ct) =>
            {
                if (await extensions.FindCompanyAsync(connection.CompanyId, ct) is not { } company)
                {
                    return Result.Failure(FiscalErrors.CompanyNotFound);
                }

                var opened = await opener.OpenAsync(connection, Adapter(company), ct);
                if (opened.IsFailure)
                {
                    return Result.Failure(opened.Error);
                }

                if (connection.Status == FiscalConnectionStates.Draft && connection.PassedTest &&
                    await store.FindActiveConnectionAsync(connection.CompanyId, ct) is { } previous)
                {
                    previous.Close(clock.GetUtcNow());
                    await store.SaveAsync(ct);
                }

                return connection.Activate(clock.GetUtcNow());
            },
            cancellationToken);

    /// <summary>Sin otra activa, los documentos que se emitan después quedan sin transmitir.</summary>
    public Task<Result> CloseAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(
            id,
            (connection, _) =>
            {
                connection.Close(clock.GetUtcNow());
                return Task.FromResult(Result.Success());
            },
            cancellationToken);

    private static Result Validate(
        FiscalProvider provider, string contract, IReadOnlyDictionary<string, string> settings, IReadOnlyDictionary<string, string> secrets)
    {
        if (contract == FiscalContracts.Default && secrets.Count > 0)
        {
            return Result.Failure(FiscalErrors.SecretsNotAllowed);
        }

        foreach (var (key, value, secret) in settings.Select(s => (s.Key, s.Value, false)).Concat(secrets.Select(s => (s.Key, s.Value, true))))
        {
            // Una credencial entre los parámetros quedaría guardada y visible: no se acepta.
            var field = provider.Fields.FirstOrDefault(f => f.Key == key && f.Secret == secret);
            if (field is null || string.IsNullOrWhiteSpace(value) || value.Length > ValueMaxLength ||
                (field.Options.Count > 0 && !field.Options.Contains(value, StringComparer.Ordinal)))
            {
                return Result.Failure(FiscalErrors.FieldInvalid.With("field", key));
            }
        }

        return Result.Success();
    }

    private string? Merge(string? stored, IReadOnlyDictionary<string, string> changes)
    {
        if (changes.Count == 0)
        {
            return stored;
        }

        // Si las anteriores ya no se pueden leer, quedan solo las nuevas y la prueba dirá cuál falta.
        var merged = new Dictionary<string, string>(
            (stored is null ? null : protector.Unprotect(stored)) ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        foreach (var (key, value) in changes)
        {
            merged[key] = value;
        }

        return protector.Protect(merged);
    }

    private IFiscalDocumentAdapter Adapter(CompanyProfile company) => extensions.Get<IFiscalDocumentAdapter>(company.Package);

    private async Task<Result> ChangeAsync(
        Guid id, Func<CompanyFiscalConnection, CancellationToken, Task<Result>> change, CancellationToken cancellationToken) =>
        await store.FindConnectionAsync(id, cancellationToken) is { } found
            ? await store.ExecuteForCompanyAsync(found.CompanyId, ct => change(found, ct), cancellationToken)
            : Result.Failure(FiscalErrors.ConnectionNotFound);
}
