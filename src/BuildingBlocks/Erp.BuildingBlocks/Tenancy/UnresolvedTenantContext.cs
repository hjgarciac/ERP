namespace Erp.BuildingBlocks.Tenancy;

/// <summary>Sin tenant: las consultas a datos de negocio fallan (cerrado por defecto).</summary>
public sealed class UnresolvedTenantContext : ITenantContext
{
    public Guid? TenantId => null;
}
