using System.Data.Common;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Erp.Modules.Inventory.Infrastructure;

internal sealed class InventoryDocuments(InventoryDbContext db) : IInventoryDocuments
{
    public void Add(object entity) => db.Add(entity);

    public uint GetRowVersion(object entity) => db.GetVersion(entity);

    public void ExpectRowVersion(object entity, uint rowVersion) => db.ExpectVersion(entity, rowVersion);

    public void Touch(object entity)
    {
        var entry = db.Entry(entity);
        if (entry.State == EntityState.Unchanged)
        {
            entry.State = EntityState.Modified;
        }
    }

    public Task<bool> HasDocumentMovementsAsync(Guid companyId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Movements.AnyAsync(m => m.CompanyId == companyId && m.Kind != MovementKind.OpeningBalance, ct), cancellationToken);

    public Task<StockAdjustment?> FindAdjustmentAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Adjustments.FirstOrDefaultAsync(a => a.Id == id, ct), cancellationToken);

    public Task<StockCount?> FindCountAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Counts.Include(c => c.Lines).AsSplitQuery().FirstOrDefaultAsync(c => c.Id == id, ct), cancellationToken);

    public Task<StockTransfer?> FindTransferAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Transfers.AsSplitQuery().FirstOrDefaultAsync(t => t.Id == id, ct), cancellationToken);

    public Task<InventoryAlert?> FindAlertAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Alerts.FirstOrDefaultAsync(a => a.Id == id, ct), cancellationToken);

    public Task<IReadOnlyDictionary<Guid, string>> ReadLotNumbersAsync(IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken)
    {
        var ids = lotIds.Distinct().ToList();
        return db.ExecuteInTenantTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async ct => await db.Lots.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Number, ct),
            cancellationToken);
    }

    public Task<IReadOnlyList<InventoryPeriod>> ListPeriodsAsync(Guid companyId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<InventoryPeriod>>(
            async ct => await db.Periods.Where(p => p.CompanyId == companyId).OrderByDescending(p => p.StartsOn).ToListAsync(ct),
            cancellationToken);

    public async Task<Result<T>> ExecuteAsync<T>(
        Func<DbTransaction, CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is { } current)
        {
            // Ya dentro de una (la del cierre, por ejemplo): quien la abrió guarda y confirma.
            return await work(current.GetDbTransaction(), cancellationToken);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await work(transaction.GetDbTransaction(), cancellationToken);
        if (result.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return result;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
