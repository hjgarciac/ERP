using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Contracts;

namespace Erp.Modules.Inventory.Infrastructure;

internal sealed class StockSummarySource(ITenantConnectionFactory connections, ITenantContext tenant) : IStockSummarySource
{
    public async Task<IReadOnlyList<StockDay>> ListDaysAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        return await Session(transaction, cancellationToken).RowsAsync(
            """
            SELECT company_id, warehouse_id, posting_date FROM inventory.stock_movement
             WHERE tenant_id = @Tenant AND company_id IS NOT NULL
             GROUP BY 1, 2, 3 ORDER BY 3, 1, 2
            """,
            new { Tenant = tenant.TenantId!.Value },
            r => new StockDay(r.GetGuid(0), r.GetGuid(1), r.Date(2)));
    }

    public async Task<IReadOnlyList<StockDayMovement>> ReadDayAsync(StockDay day, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        return await Session(transaction, cancellationToken).RowsAsync(
            $"""
            SELECT product_id, kind, count(*),
                   coalesce(sum(qty) FILTER (WHERE qty > 0), 0), coalesce(-sum(qty) FILTER (WHERE qty < 0), 0),
                   coalesce(sum(value) FILTER (WHERE qty > 0), 0), coalesce(-sum(value) FILTER (WHERE qty < 0), 0)
              FROM (SELECT m.product_id, m.kind, m.qty_base AS qty, coalesce({CostMovements.CurrentValue}, 0) AS value
                      FROM inventory.stock_movement AS m
                     WHERE m.tenant_id = @Tenant AND m.company_id = @CompanyId AND m.posting_date = @Day AND m.warehouse_id = @WarehouseId) AS m
             GROUP BY product_id, kind
            """,
            new { Tenant = tenant.TenantId!.Value, day.CompanyId, day.WarehouseId, day.Day },
            r => new StockDayMovement(
                r.GetGuid(0), r.GetString(1), r.GetInt64(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6)));
    }

    private static SqlSession Session(TenantTransaction transaction, CancellationToken cancellationToken) =>
        new(transaction.Transaction, Guid.Empty, Guid.Empty, default, cancellationToken);
}
