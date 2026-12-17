using System.Data.Common;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Domain;

namespace Erp.Modules.Inventory.Infrastructure;

internal sealed class CountSheets(ITenantContext tenant) : ICountSheets
{
    private const string LineKey =
        """
        tenant_id = @Tenant AND count_id = @Count AND product_id = @Product
        AND location_id IS NOT DISTINCT FROM @Location AND lot_id IS NOT DISTINCT FROM @Lot
        """;

    private Guid Tenant => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    public async Task<IReadOnlyList<FrozenStock>> ReadStockAsync(
        Guid warehouseId, Guid? locationId, DbTransaction transaction, CancellationToken cancellationToken) =>
        await Session(transaction, null, cancellationToken).RowsAsync(
            """
            SELECT product_id, location_id, lot_id, on_hand FROM inventory.stock_balance
             WHERE tenant_id = @Tenant AND warehouse_id = @Warehouse AND (@Location::uuid IS NULL OR location_id = @Location::uuid)
             ORDER BY product_id, location_id NULLS FIRST, lot_id NULLS FIRST
            """,
            new { Tenant, Warehouse = warehouseId, Location = locationId },
            r => new FrozenStock(r.GetGuid(0), r.NullableGuid(1), r.NullableGuid(2), r.GetDecimal(3)));

    public async Task<CountStatus?> LockAsync(Guid countId, bool exclusive, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var status = await Session(transaction, null, cancellationToken).ScalarAsync<string>(
            $"SELECT status FROM inventory.stock_count WHERE tenant_id = @Tenant AND id = @Id FOR {(exclusive ? "UPDATE" : "SHARE")}",
            new { Tenant, Id = countId });
        return status is null ? null : InventoryNames.CountStatuses.Read(status);
    }

    public async Task<CountLineState> CaptureAsync(
        Guid countId, CountCapture capture, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var sql = Session(transaction, capture, cancellationToken);
        var parameters = new
        {
            Tenant, Count = countId, Product = capture.ProductId, Warehouse = capture.WarehouseId, Location = capture.LocationId,
            Lot = capture.LotId, Quantity = capture.Quantity, capture.Replace, sql.Now, sql.User, capture.FrozenAt, Id = Guid.CreateVersion7(),
        };
        const string Counted = "CASE WHEN @Replace THEN @Quantity ELSE coalesce(l.counted, 0) + @Quantity END";
        var updated = await sql.RowsAsync(
            $"""
            UPDATE inventory.stock_count_line AS l
               SET counted = {Counted}, counted_at = @Now, counted_by = @User, updated_at = @Now, updated_by = @User
             WHERE {LineKey}
            RETURNING l.id, l.theoretical, l.counted
            """,
            parameters,
            Read);
        if (updated.Count == 1)
        {
            return updated[0];
        }

        // No estaba en la hoja (el sistema no sabía que hubiera): lo teórico es lo que había al congelar.
        var inserted = await sql.RowsAsync(
            $"""
            INSERT INTO inventory.stock_count_line AS l
                   (tenant_id, id, count_id, product_id, location_id, lot_id, theoretical, counted, counted_at, counted_by, created_at, created_by)
            SELECT @Tenant, @Id, @Count, @Product, @Location, @Lot,
                   coalesce((SELECT b.on_hand FROM inventory.stock_balance AS b
                              WHERE b.tenant_id = @Tenant AND b.product_id = @Product AND b.warehouse_id = @Warehouse
                                AND b.location_id IS NOT DISTINCT FROM @Location AND b.lot_id IS NOT DISTINCT FROM @Lot), 0)
                   - coalesce((SELECT sum(m.qty_base) FROM inventory.stock_movement AS m
                                WHERE m.tenant_id = @Tenant AND m.product_id = @Product AND m.warehouse_id = @Warehouse
                                  AND m.location_id IS NOT DISTINCT FROM @Location AND m.lot_id IS NOT DISTINCT FROM @Lot
                                  AND m.created_at > @FrozenAt), 0),
                   @Quantity, @Now, @User, @Now, @User
            ON CONFLICT (tenant_id, count_id, product_id, location_id, lot_id) DO UPDATE
               SET counted = {Counted}, counted_at = @Now, counted_by = @User, updated_at = @Now, updated_by = @User
            RETURNING l.id, l.theoretical, l.counted
            """,
            parameters,
            Read);
        return inserted[0];

        CountLineState Read(DbDataReader r) =>
            new(r.GetGuid(0), capture.ProductId, capture.LocationId, capture.LotId, r.GetDecimal(1), r.GetDecimal(2));
    }

    public async Task<Guid?> FindLotAsync(Guid productId, string number, DbTransaction transaction, CancellationToken cancellationToken) =>
        await Session(transaction, null, cancellationToken).ScalarAsync<Guid?>(
            "SELECT id FROM inventory.lot WHERE tenant_id = @Tenant AND product_id = @Product AND number = @Number",
            new { Tenant, Product = productId, Number = number });

    private SqlSession Session(DbTransaction transaction, CountCapture? capture, CancellationToken cancellationToken) =>
        new(transaction, Tenant, capture?.UserId ?? Guid.Empty, capture?.Now ?? DateTimeOffset.UnixEpoch, cancellationToken);
}
