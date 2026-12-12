using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// Concurrencia optimista con la columna de sistema <c>xmin</c> de PostgreSQL: cambia con cada UPDATE, sin columna
/// propia. Si otro proceso modificó la fila, <c>SaveChanges</c> lanza <see cref="DbUpdateConcurrencyException"/> y la
/// API responde 409 <c>concurrency.conflict</c>.
/// </summary>
public static class OptimisticConcurrency
{
    public const string VersionProperty = "xmin";

    /// <summary>Usa <c>xmin</c> como token de concurrencia. Obligatorio en maestros.</summary>
    public static EntityTypeBuilder<TEntity> UseXminConcurrency<TEntity>(this EntityTypeBuilder<TEntity> builder)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Property<uint>(VersionProperty).IsRowVersion();
        return builder;
    }

    /// <summary>Versión de la fila tal como se leyó; se entrega al cliente para que la devuelva al editar.</summary>
    public static uint GetVersion<TEntity>(this DbContext db, TEntity entity)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Entry(entity).Property<uint>(VersionProperty).CurrentValue;
    }

    /// <summary>
    /// Exige que la fila siga en la versión que vio el cliente. Sin esto solo se detectan cambios entre la lectura y la
    /// escritura de la misma petición, no los ocurridos mientras el usuario editaba el formulario.
    /// </summary>
    public static void ExpectVersion<TEntity>(this DbContext db, TEntity entity, uint version)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(db);
        db.Entry(entity).Property<uint>(VersionProperty).OriginalValue = version;
    }
}
