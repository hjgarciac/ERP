namespace Erp.BuildingBlocks.Tenancy;

/// <summary>
/// Tenant de la operación en curso. En HTTP sale del claim del token y en colas del header del mensaje;
/// nunca del body de la petición.
/// </summary>
public interface ITenantContext
{
    /// <summary>Tenant actual, o <c>null</c> si no se resolvió (p. ej. migraciones).</summary>
    Guid? TenantId { get; }
}
