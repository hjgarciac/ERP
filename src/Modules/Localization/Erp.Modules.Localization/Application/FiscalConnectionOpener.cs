using System.Text.Json;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Platform.Contracts.Tenants;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Localization.Application;

/// <summary>
/// Convierte una conexión guardada en la que recibe el adaptador, con sus credenciales descifradas. Todo lo que habla con un
/// proveedor pasa por aquí, así que aquí se impide usar un simulador donde no se debe.
/// </summary>
internal sealed class FiscalConnectionOpener(
    IFiscalSecretProtector protector, IPlatformTenantsApi tenants, IOptions<FiscalOptions> options)
{
    /// <summary>Comprueba el permiso para simular; <c>Success</c> si el ambiente no es simulado.</summary>
    public async Task<Result> CheckEnvironmentAsync(FiscalEnvironment environment, CancellationToken cancellationToken) =>
        environment != FiscalEnvironment.Simulated || options.Value.AllowSimulated ||
        await tenants.GetCurrentAsync(cancellationToken) is { IsTest: true }
            ? Result.Success()
            : Result.Failure(FiscalErrors.SimulatorNotAllowed);

    /// <summary>
    /// Contratos con los que una empresa puede usar un proveedor. El predeterminado solo sirve si el despliegue trae las credenciales que pide.
    /// </summary>
    public IReadOnlyList<string> ContractsFor(FiscalProvider provider) =>
        HasCredentials(provider, AccountOf(provider.Code).Secrets.AsReadOnly()) ? [FiscalContracts.Default, FiscalContracts.Own] : [FiscalContracts.Own];

    /// <summary>Deja la conexión lista para usarla: comprueba el ambiente y descifra las credenciales.</summary>
    /// <param name="adapter">El del paquete de la empresa.</param>
    public async Task<Result<FiscalConnection>> OpenAsync(
        CompanyFiscalConnection connection, IFiscalDocumentAdapter adapter, CancellationToken cancellationToken)
    {
        var allowed = await CheckEnvironmentAsync(connection.Environment, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<FiscalConnection>(allowed.Error);
        }

        if (Find(adapter, connection.Provider, connection.Environment) is not { } provider)
        {
            return Result.Failure<FiscalConnection>(FiscalErrors.ProviderUnknown);
        }

        var settings = ReadSettings(connection.Settings);
        IReadOnlyDictionary<string, string>? secrets;
        if (connection.Contract == FiscalContracts.Default)
        {
            // Lo del despliegue manda: si la empresa pudiera cambiar, por ejemplo, la dirección, recibiría credenciales ajenas.
            var account = AccountOf(connection.Provider);
            foreach (var (key, value) in account.Settings)
            {
                settings[key] = value;
            }

            secrets = new Dictionary<string, string>(account.Secrets, StringComparer.Ordinal);
        }
        else
        {
            secrets = connection.ProtectedSecrets is { } stored ? protector.Unprotect(stored) : new Dictionary<string, string>();
        }

        if (secrets is null || !HasCredentials(provider, secrets))
        {
            return Result.Failure<FiscalConnection>(FiscalErrors.SecretsUnavailable);
        }

        return provider.Fields.FirstOrDefault(f => f is { Secret: false, Required: true } && !HasValue(settings, f.Key)) is { } missing
            ? Result.Failure<FiscalConnection>(FiscalErrors.FieldInvalid.With("field", missing.Key))
            : Result.Success(new FiscalConnection(
                connection.Id, connection.CompanyId, connection.Provider, connection.Environment, settings, secrets));
    }

    public static FiscalProvider? Find(IFiscalDocumentAdapter adapter, string provider, FiscalEnvironment environment) =>
        adapter.Providers.FirstOrDefault(p => p.Code == provider && p.Environments.Contains(environment));

    public static Dictionary<string, string> ReadSettings(string json) => JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];

    private FiscalOptions.ProviderAccount AccountOf(string provider) =>
        options.Value.Accounts.TryGetValue(provider, out var found) ? found : new FiscalOptions.ProviderAccount();

    private static bool HasCredentials(FiscalProvider provider, IReadOnlyDictionary<string, string> secrets) =>
        provider.Fields.All(f => f is not { Secret: true, Required: true } || HasValue(secrets, f.Key));

    private static bool HasValue(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value);
}
