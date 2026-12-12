namespace Erp.BuildingBlocks.Tenancy;

/// <summary>Sin tenant (p. ej. contextos de migración): las consultas a datos de negocio fallan (cerrado por defecto).</summary>
public sealed class UnresolvedTenantContext : ITenantContext
{
    public Guid? TenantId => null;
}
