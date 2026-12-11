namespace Erp.BuildingBlocks.Tenancy;

/// <summary>Tenant fijo para un alcance (p. ej. un mensaje de cola procesado por un worker).</summary>
public sealed class FixedTenantContext(Guid tenantId) : ITenantContext
{
    public Guid? TenantId { get; } = tenantId;
}
