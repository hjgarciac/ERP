using System.Data.Common;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Receivables.Application;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Erp.Modules.Receivables.Infrastructure;

internal sealed class LedgerWriters(ReceivablesDbContext db, ITenantContext tenant, ICurrentUser user, TimeProvider clock) : ILedgerWriters
{
    public ILedgerWriter On(DbTransaction transaction, CancellationToken cancellationToken) =>
        new LedgerSql(
            transaction,
            tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto."),
            user.UserId,
            clock.GetUtcNow(),
            cancellationToken);

    public async Task<Result<T>> InTransactionAsync<T>(
        Func<ILedgerWriter, DbTransaction, Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var dbTransaction = transaction.GetDbTransaction();
        Result<T> result;
        try
        {
            result = await work(On(dbTransaction, cancellationToken), dbTransaction);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

        if (result.IsFailure)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return result;
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
