namespace Erp.BuildingBlocks.Tenancy;

/// <summary>
/// Implementación scoped de <see cref="ITenantContext"/>: tenant y shard del alcance actual. Lo establece UNA vez quien
/// abre el alcance (middleware HTTP, middleware de mensajes o <see cref="TenantScopeFactory"/>) tras validar el tenant
/// en el catálogo; después no se puede cambiar.
/// </summary>
public sealed class TenantContext : ITenantContext, ITenantScopeInitializer
{
    public Guid? TenantId { get; private set; }

    /// <summary>Base de datos del tenant. Solo para infraestructura (DbContext, fábrica de conexiones).</summary>
    public TenantShard? Shard { get; private set; }

    public void Set(Guid tenantId, TenantShard shard)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("El tenant no puede ser el UUID vacío.", nameof(tenantId));
        }

        ArgumentNullException.ThrowIfNull(shard);
        if (TenantId is not null)
        {
            throw new InvalidOperationException("El tenant del alcance ya está establecido y no se puede cambiar.");
        }

        TenantId = tenantId;
        Shard = shard;
    }
}
