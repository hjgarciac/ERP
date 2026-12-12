using Microsoft.EntityFrameworkCore;

namespace Erp.BuildingBlocks.Persistence;

public static class TenantTransactionExtensions
{
    /// <summary>
    /// Ejecuta <paramref name="work"/> dentro de una transacción del DbContext (la abre y la confirma si no hay una en
    /// curso). Obligatorio para leer con PgBouncer en modo transacción, donde el tenant solo se fija dentro de una
    /// transacción; en modo sesión es inocuo. Si <paramref name="work"/> falla, la transacción se revierte.
    /// </summary>
    public static async Task<T> ExecuteInTenantTransactionAsync<T>(
        this DbContext db, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(work);
        if (db.Database.CurrentTransaction is not null)
        {
            return await work(cancellationToken);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await work(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
