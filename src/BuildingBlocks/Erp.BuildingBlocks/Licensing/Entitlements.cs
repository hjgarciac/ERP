using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.Licensing;

/// <summary>
/// Derechos comerciales del tenant: módulos y funcionalidades que puede usar hoy según su plan, complementos y
/// excepciones. No tienen que ver con los feature flags técnicos (<see cref="FeatureFlags.IFeatureFlags"/>).
/// </summary>
public interface IEntitlements
{
    /// <summary>Sin suscripción, o sin el módulo de plataforma, no hay ningún derecho.</summary>
    Task<TenantEntitlements> GetAsync(Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>Lo contratado en un momento dado.</summary>
/// <param name="Modules">Códigos de módulo (primer segmento de los permisos del módulo).</param>
/// <param name="Features">Códigos de funcionalidades finas.</param>
/// <param name="Included">Cantidades incluidas.</param>
public sealed record TenantEntitlements(
    IReadOnlyCollection<string> Modules, IReadOnlyCollection<string> Features, IncludedLimits Included)
{
    /// <summary>Ningún derecho.</summary>
    public static readonly TenantEntitlements None = new([], [], IncludedLimits.Nothing);

    public bool HasModule(string module) => Modules.Contains(module, StringComparer.Ordinal);

    public bool HasFeature(string feature) => Features.Contains(feature, StringComparer.Ordinal);
}

/// <summary>Límites del plan más los complementos. <c>null</c> = sin límite (a medida).</summary>
/// <param name="Companies">Empresas.</param>
/// <param name="Branches">Sucursales.</param>
/// <param name="FiscalDocuments">Documentos fiscales por mes.</param>
/// <param name="Users">Usuarios activos por mes: solo influyen en el precio.</param>
/// <param name="StorageBytes">Almacenamiento.</param>
public sealed record IncludedLimits(int? Companies, int? Branches, long? FiscalDocuments, long? Users, long? StorageBytes)
{
    public static readonly IncludedLimits Nothing = new(0, 0, 0, 0, 0);
}

/// <summary>Motivos por los que el contrato del tenant no permite algo. Sus códigos son contrato público.</summary>
public static class LicensingErrors
{
    public static readonly Error ModuleNotLicensed =
        new("platform.module_not_licensed", "El plan contratado no incluye este módulo.", ErrorType.Forbidden);
}

/// <summary>Sin módulo de plataforma: ningún derecho (cerrado por defecto).</summary>
internal sealed class NoEntitlements : IEntitlements
{
    public Task<TenantEntitlements> GetAsync(Guid tenantId, CancellationToken cancellationToken) =>
        Task.FromResult(TenantEntitlements.None);
}
