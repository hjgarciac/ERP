namespace Erp.SharedKernel.Domain;

/// <summary>
/// Entidad de un tenant. El dominio no asigna <see cref="TenantId"/>: la infraestructura lo toma del contexto al
/// insertar, lo pone primero en la PK y en cada índice, filtra las consultas por él y rechaza cualquier cambio.
/// </summary>
public abstract class TenantOwnedEntity<TId> : Entity<TId>, ITenantOwned
    where TId : notnull
{
    protected TenantOwnedEntity(TId id)
        : base(id)
    {
    }

    public Guid TenantId { get; private set; }
}

/// <summary>Raíz de agregado de un tenant; mismas reglas que <see cref="TenantOwnedEntity{TId}"/>.</summary>
public abstract class TenantOwnedAggregateRoot<TId> : AggregateRoot<TId>, ITenantOwned
    where TId : notnull
{
    protected TenantOwnedAggregateRoot(TId id)
        : base(id)
    {
    }

    public Guid TenantId { get; private set; }
}
