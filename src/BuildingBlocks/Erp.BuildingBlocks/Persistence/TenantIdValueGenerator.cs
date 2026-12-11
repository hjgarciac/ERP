using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.ValueGeneration;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// Asigna <c>tenant_id</c> al agregar una entidad de tenant que no lo trae (<see cref="Guid.Empty"/>), con el tenant
/// del contexto. Sin tenant lanza: no se crean filas huérfanas.
/// </summary>
internal sealed class TenantIdValueGenerator : ValueGenerator<Guid>
{
    public override bool GeneratesTemporaryValues => false;

    public override Guid Next(EntityEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Context is ModuleDbContext context
            ? context.TenantIdForNewEntities
            : throw new InvalidOperationException("Las entidades de tenant solo se guardan con un ModuleDbContext.");
    }
}
