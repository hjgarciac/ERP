using System.Runtime.CompilerServices;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Contracts;

namespace Erp.Modules.Inventory.Infrastructure;

internal sealed class ReplenishmentReport(IReportConnectionFactory reports, ITenantContext tenant) : IReplenishmentReport
{
    private static readonly Keyset<StockLevelRow> ByProduct = Keyset.For<StockLevelRow>()
        .Ascending(r => r.ProductId, "s.product_id").Unique(r => r.WarehouseId, "s.warehouse_id");

    public async Task<ReportPage<StockLevelRow>> ListAsync(StockLevelFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken);
        return await connection.PageAsync(Query(filter), page, cancellationToken);
    }

    public async IAsyncEnumerable<StockLevelRow> StreamAsync(
        StockLevelFilter filter, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken, export: true);
        await foreach (var row in connection.StreamAsync(Query(filter), cancellationToken))
        {
            yield return row;
        }
    }

    public async Task<int> CountAsync(StockLevelFilter filter, CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken);
        return await connection.SingleAsync<int>($"SELECT count(*)::int {From(filter.Status)}", Parameters(filter), cancellationToken);
    }

    private ReportQuery<StockLevelRow> Query(StockLevelFilter filter) => new(
        ByProduct,
        k => $"""
            SELECT s.product_id AS ProductId, s.warehouse_id AS WarehouseId, s.min_quantity AS MinQuantity, s.max_quantity AS MaxQuantity,
                   b.on_hand AS OnHand, b.reserved AS Reserved, b.in_transit AS InTransit
            {From(filter.Status)} AND {k.Where}
             ORDER BY {k.OrderBy} LIMIT {k.Limit}
            """,
        Parameters(filter));

    private static string From(StockLevelStatus? status) =>
        $"""
          FROM inventory.stock_level AS s
         CROSS JOIN LATERAL (
               SELECT coalesce(sum(b.on_hand), 0) AS on_hand, coalesce(sum(b.reserved), 0) AS reserved, coalesce(sum(b.in_transit), 0) AS in_transit
                 FROM inventory.stock_balance AS b
                WHERE b.tenant_id = s.tenant_id AND b.product_id = s.product_id AND b.warehouse_id = s.warehouse_id) AS b
         WHERE s.tenant_id = @Tenant AND s.company_id = @CompanyId
           AND (@Warehouses::uuid[] IS NULL OR s.warehouse_id = ANY(@Warehouses::uuid[]))
           AND {status switch
           {
               StockLevelStatus.BelowMinimum => "b.on_hand - b.reserved < s.min_quantity",
               StockLevelStatus.AboveMaximum => "b.on_hand > s.max_quantity",
               _ => "TRUE",
           }}
        """;

    private object Parameters(StockLevelFilter filter) =>
        new { Tenant = tenant.TenantId!.Value, filter.CompanyId, Warehouses = filter.Warehouses?.ToArray() };
}
