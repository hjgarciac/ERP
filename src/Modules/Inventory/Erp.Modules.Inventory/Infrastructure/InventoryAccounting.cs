using Erp.BuildingBlocks.Accounting;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>
/// Asientos de los ajustes de inventario para la exportación contable: el valor con que entró o salió cada ajuste, contra
/// <c>inventory.adjustment.{motivo}</c>. Entradas y salidas por compras y ventas van en los asientos de esos módulos (MVP).
/// </summary>
internal sealed class InventoryAccountingSource(InventoryDbContext db, IOrganizationDirectory organization) : IAccountingMovementSource
{
    public const string AdjustmentType = "inventory.adjustment";

    public string Source => "inventory";

    public async Task<IReadOnlyList<AccountingMovement>> ListAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var rows = await db.ExecuteInTenantTransactionAsync(
            ct => db.Movements.AsNoTracking()
                .Where(m => m.Kind == MovementKind.Adjustment && m.CompanyId == companyId && m.Value != null
                    && m.PostingDate >= from && m.PostingDate <= to)
                .GroupBy(m => new { m.SourceId, m.PostingDate, m.WarehouseId })
                .Select(g => new { g.Key.SourceId, g.Key.PostingDate, g.Key.WarehouseId, Value = g.Sum(m => m.Value!.Value) })
                .ToListAsync(ct),
            cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var sourceIds = rows.Select(r => r.SourceId).Distinct().ToList();
        var reasons = await db.ExecuteInTenantTransactionAsync(
            ct => db.Adjustments.AsNoTracking().Where(a => sourceIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Reason, ct),
            cancellationToken);
        var warehouses = await organization.FindWarehousesAsync([.. rows.Select(r => r.WarehouseId).Distinct()], cancellationToken);
        var currencies = new Dictionary<Guid, string>();
        foreach (var branchId in warehouses.Values.Select(w => w.BranchId).Distinct())
        {
            if (await organization.FindBranchAsync(branchId, cancellationToken) is { } branch)
            {
                currencies[branchId] = branch.CompanyBaseCurrency;
            }
        }

        var result = new List<AccountingMovement>();
        foreach (var row in rows.Where(r => r.Value != 0))
        {
            var currency = warehouses.TryGetValue(row.WarehouseId, out var warehouse) && currencies.TryGetValue(warehouse.BranchId, out var found)
                ? found
                : string.Empty;
            var reason = reasons.TryGetValue(row.SourceId, out var r) ? AccountingCategories.Segment(r.ToString()) : "general";
            result.Add(AccountingMovement.Of(
                row.PostingDate, Source, AdjustmentType, row.SourceId, null, null, "inventory.stock", row.Value, currency, row.Value, 1m));
            result.Add(AccountingMovement.Of(
                row.PostingDate, Source, AdjustmentType, row.SourceId, null, null, "inventory.adjustment." + reason, -row.Value, currency, -row.Value, 1m));
        }

        return result;
    }
}
