using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Contracts.Parameters;
using Erp.Modules.Platform.Domain.Parameters;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Application.Parameters;

internal interface IParameterValueRepository
{
    /// <summary>Valores vigentes del tenant, en todos los niveles.</summary>
    Task<IReadOnlyList<ParameterValue>> ListCurrentAsync(CancellationToken cancellationToken);

    /// <summary>Valor vigente fijado exactamente en ese nivel.</summary>
    Task<ParameterValue?> FindCurrentAsync(string key, Guid? companyId, Guid? branchId, CancellationToken cancellationToken);

    /// <summary>Los últimos cambios en ese nivel, del más reciente al más antiguo.</summary>
    Task<IReadOnlyList<ParameterChange>> ListHistoryAsync(
        string key, Guid? companyId, Guid? branchId, int limit, CancellationToken cancellationToken);

    void Add(ParameterValue value);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

/// <param name="Value">Valor.</param>
/// <param name="ValidFrom">Desde cuándo rigió.</param>
/// <param name="SetBy">Quién lo fijó (id en el proveedor de identidad).</param>
/// <param name="ValidTo">Hasta cuándo; <c>null</c> = vigente.</param>
/// <param name="ClosedBy">Quién lo cambió o lo quitó.</param>
internal sealed record ParameterChange(string Value, DateTimeOffset ValidFrom, Guid SetBy, DateTimeOffset? ValidTo, Guid? ClosedBy);

/// <summary>Descarta en todos los procesos los valores leídos de un tenant.</summary>
public interface IParameterCache
{
    /// <summary>Falla si la caché no responde: el mensaje debe reintentarse.</summary>
    Task InvalidateAsync(Guid tenantId);

    Task TryInvalidateAsync(Guid tenantId);
}

/// <param name="Definition">Declaración.</param>
/// <param name="Value">Valor que rige en ese nivel.</param>
/// <param name="Source">De dónde sale; <c>null</c> = valor por defecto.</param>
/// <param name="ValueId">Id del valor fijado en ese mismo nivel; <c>null</c> si lo hereda.</param>
internal sealed record ParameterSetting(ParameterDefinition Definition, string Value, ParameterLevel? Source, Guid? ValueId);

/// <summary>Parámetros del tenant, por nivel, con su historial.</summary>
internal sealed class ParameterAdministration(
    ParameterCatalog catalog,
    IParameterValueRepository values,
    IScopeResolver scopes,
    IIntegrationEventPublisher events,
    IParameterCache cache,
    ITenantContext tenant,
    TimeProvider clock)
{
    public const int HistoryLimit = 50;

    /// <summary>Los parámetros que se pueden fijar en ese nivel, con el valor que rige allí.</summary>
    public async Task<Result<IReadOnlyList<ParameterSetting>>> ListAsync(Guid? companyId, Guid? branchId, CancellationToken cancellationToken)
    {
        if (await CheckScopeAsync(companyId, branchId, cancellationToken) is { } error)
        {
            return Result.Failure<IReadOnlyList<ParameterSetting>>(error);
        }

        var level = ParameterValue.LevelOf(companyId, branchId);
        var current = await values.ListCurrentAsync(cancellationToken);
        return Result.Success<IReadOnlyList<ParameterSetting>>(
        [
            .. catalog.All.Where(d => d.Level >= level).OrderBy(d => d.Key, StringComparer.Ordinal)
                .Select(d => Describe(d, current, companyId, branchId)),
        ]);
    }

    /// <summary>Fija o quita el valor de un nivel, conservando el anterior en el historial.</summary>
    /// <param name="key">Parámetro.</param>
    /// <param name="companyId">Empresa, si se fija para una (o para una de sus sucursales).</param>
    /// <param name="branchId">Sucursal.</param>
    /// <param name="value"><c>null</c> = quitar el valor de este nivel y heredar.</param>
    /// <param name="expectedValueId">El valor que vio quien edita: si ya es otro, no se pisa.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<ParameterSetting>> SetAsync(
        string key, Guid? companyId, Guid? branchId, string? value, Guid? expectedValueId, CancellationToken cancellationToken)
    {
        if (!catalog.TryGet(key, out var definition))
        {
            return Result.Failure<ParameterSetting>(ParameterErrors.NotFound);
        }

        if (ParameterValue.LevelOf(companyId, branchId) > definition.Level)
        {
            return Result.Failure<ParameterSetting>(ParameterErrors.LevelNotAllowed);
        }

        if (await CheckScopeAsync(companyId, branchId, cancellationToken) is { } error)
        {
            return Result.Failure<ParameterSetting>(error);
        }

        var normalized = value is null ? null : definition.Normalize(value);
        if (value is not null && normalized is null)
        {
            return Result.Failure<ParameterSetting>(ParameterErrors.ValueInvalid.With("key", key));
        }

        var changed = await values.ExecuteInTransactionAsync(
            async ct =>
            {
                var existing = await values.FindCurrentAsync(key, companyId, branchId, ct);
                if (existing?.Id != expectedValueId)
                {
                    return Result.Failure<bool>(CommonErrors.ConcurrencyConflict);
                }

                if (existing?.Value == normalized)
                {
                    return Result.Success(false);
                }

                // Se cierra antes de crear: solo puede haber un valor vigente por nivel.
                var now = clock.GetUtcNow();
                existing?.Close(now);
                if (normalized is not null)
                {
                    await values.SaveChangesAsync(ct);
                    values.Add(ParameterValue.Set(key, companyId, branchId, normalized, now));
                }

                events.Publish(new ParametersChanged());
                await values.SaveChangesAsync(ct);
                return Result.Success(true);
            },
            cancellationToken);
        if (changed.IsFailure)
        {
            return Result.Failure<ParameterSetting>(changed.Error);
        }

        if (changed.Value)
        {
            await cache.TryInvalidateAsync(tenant.TenantId!.Value);
        }

        return Result.Success(Describe(definition, await values.ListCurrentAsync(cancellationToken), companyId, branchId));
    }

    public async Task<Result<IReadOnlyList<ParameterChange>>> GetHistoryAsync(
        string key, Guid? companyId, Guid? branchId, CancellationToken cancellationToken) =>
        catalog.TryGet(key, out _)
            ? Result.Success(await values.ListHistoryAsync(key, branchId is null ? companyId : null, branchId, HistoryLimit, cancellationToken))
            : Result.Failure<IReadOnlyList<ParameterChange>>(ParameterErrors.NotFound);

    private static ParameterSetting Describe(
        ParameterDefinition definition, IReadOnlyList<ParameterValue> current, Guid? companyId, Guid? branchId)
    {
        var resolved = ParameterResolution.Resolve(
            current.Where(v => v.Key == definition.Key), v => v.CompanyId, v => v.BranchId, companyId, branchId);

        // Un valor que dejó de cumplir la declaración no rige: se muestra el valor por defecto, como al leerlo.
        var valid = resolved is null ? null : definition.Normalize(resolved.Value);
        return new ParameterSetting(
            definition,
            valid ?? definition.DefaultText,
            valid is null ? null : resolved!.Level,
            resolved is not null && resolved.Level == ParameterValue.LevelOf(companyId, branchId) ? resolved.Id : null);
    }

    private async Task<Error?> CheckScopeAsync(Guid? companyId, Guid? branchId, CancellationToken cancellationToken)
    {
        if (branchId is not null && companyId is null)
        {
            return ParameterErrors.ScopeInvalid;
        }

        if (companyId is not { } company)
        {
            return null;
        }

        // La sucursal tiene que ser de esa empresa: el valor se guarda con las dos.
        var companyScope = new DataScopeRef(DataScopeKind.Company, company);
        var valid = branchId is { } branch
            ? (await scopes.GetContainingAsync(new DataScopeRef(DataScopeKind.Branch, branch), cancellationToken)).Contains(companyScope)
            : await scopes.ExistsAsync(companyScope, cancellationToken);
        return valid ? null : ParameterErrors.ScopeInvalid;
    }
}

/// <summary>Herencia sucursal → empresa → tenant. La única: la usan la lectura de los módulos y el panel.</summary>
internal static class ParameterResolution
{
    /// <summary>El valor que rige: el del nivel más concreto que lo tenga.</summary>
    /// <param name="candidates">Valores vigentes de un parámetro.</param>
    /// <param name="companyOf">Empresa del valor.</param>
    /// <param name="branchOf">Sucursal del valor.</param>
    /// <param name="companyId">Empresa desde la que se lee.</param>
    /// <param name="branchId">Sucursal desde la que se lee.</param>
    public static T? Resolve<T>(
        IEnumerable<T> candidates, Func<T, Guid?> companyOf, Func<T, Guid?> branchOf, Guid? companyId, Guid? branchId)
        where T : class =>
        candidates
            .Where(v => branchOf(v) is { } branch ? branch == branchId : companyOf(v) is not { } company || company == companyId)
            .MaxBy(v => ParameterValue.LevelOf(companyOf(v), branchOf(v)));
}
