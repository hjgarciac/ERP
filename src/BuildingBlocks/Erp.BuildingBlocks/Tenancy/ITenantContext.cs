namespace Erp.BuildingBlocks.Tenancy;

/// <summary>
/// Tenant de la operación en curso. En HTTP sale del claim <c>tenant_id</c> del token, en colas del header
/// <c>tenant-id</c> del mensaje y en trabajos en segundo plano de <see cref="TenantScopeFactory"/>; nunca del body.
/// </summary>
public interface ITenantContext
{
    /// <summary>Tenant actual, o <c>null</c> si no se resolvió (p. ej. migraciones u operaciones de plataforma).</summary>
    Guid? TenantId { get; }
}
