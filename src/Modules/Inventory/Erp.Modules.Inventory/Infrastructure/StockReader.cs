using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;

namespace Erp.Modules.Inventory.Infrastructure;

internal sealed class StockReader(ITenantConnectionFactory connections, ITenantContext tenant) : IStockReader
{
    public async Task<IReadOnlyList<StockBatch>> ListBatchesAsync(Guid productId, Guid warehouseId, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        await using var reader = await transaction.Connection.ExecuteReaderAsync(new CommandDefinition(
            """
            SELECT b.location_id, b.lot_id, l.number, l.expires_on, b.on_hand - b.reserved
              FROM inventory.stock_balance AS b
              LEFT JOIN inventory.lot AS l ON l.tenant_id = b.tenant_id AND l.product_id = b.product_id AND l.id = b.lot_id
             WHERE b.tenant_id = @Tenant AND b.product_id = @Product AND b.warehouse_id = @Warehouse AND b.on_hand > b.reserved
            """,
            new { Tenant = tenant.TenantId, Product = productId, Warehouse = warehouseId },
            transaction.Transaction,
            cancellationToken: cancellationToken));
        var batches = new List<StockBatch>();
        while (await reader.ReadAsync(cancellationToken))
        {
            batches.Add(new StockBatch(
                await reader.IsDBNullAsync(0, cancellationToken) ? null : reader.GetGuid(0),
                await reader.IsDBNullAsync(1, cancellationToken) ? null : reader.GetGuid(1),
                await reader.IsDBNullAsync(2, cancellationToken) ? null : reader.GetString(2),
                await reader.IsDBNullAsync(3, cancellationToken) ? null : await reader.GetFieldValueAsync<DateOnly>(3, cancellationToken),
                reader.GetDecimal(4)));
        }

        return batches;
    }

    public async Task<IReadOnlyList<StockAvailability>> GetAvailabilityAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var found = await transaction.Connection.QueryAsync<StockAvailability>(new CommandDefinition(
            AvailabilitySql, new { Tenant = tenant.TenantId, Products = productIds.Distinct().ToArray() }, transaction.Transaction,
            cancellationToken: cancellationToken));
        return found.AsList();
    }

    public async Task<IReadOnlyList<StockReservationState>> FindReservationsAsync(
        IReadOnlyCollection<Guid> reservationIds, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        await using var reader = await transaction.Connection.ExecuteReaderAsync(new CommandDefinition(
            """
            SELECT r.id, r.product_id, r.warehouse_id, r.location_id, l.number, l.expires_on, r.remaining, r.status = 'active'
              FROM inventory.stock_reservation AS r
              LEFT JOIN inventory.lot AS l ON l.tenant_id = r.tenant_id AND l.product_id = r.product_id AND l.id = r.lot_id
             WHERE r.tenant_id = @Tenant AND r.id = ANY(@Ids)
             ORDER BY r.id
            """,
            new { Tenant = tenant.TenantId, Ids = reservationIds.Distinct().ToArray() },
            transaction.Transaction,
            cancellationToken: cancellationToken));
        var found = new List<StockReservationState>();
        while (await reader.ReadAsync(cancellationToken))
        {
            found.Add(new StockReservationState(
                reader.GetGuid(0),
                reader.GetGuid(1),
                new StockPlace(reader.GetGuid(2), await reader.IsDBNullAsync(3, cancellationToken) ? null : reader.GetGuid(3)),
                await reader.IsDBNullAsync(4, cancellationToken) ? null : reader.GetString(4),
                await reader.IsDBNullAsync(5, cancellationToken) ? null : await reader.GetFieldValueAsync<DateOnly>(5, cancellationToken),
                reader.GetDecimal(6),
                reader.GetBoolean(7)));
        }

        return found;
    }

    /// <summary>Usa <c>ix_stock_balance_key</c>: solo lee las filas de esos productos.</summary>
    internal const string AvailabilitySql =
        """
        SELECT product_id AS "ProductId", warehouse_id AS "WarehouseId", sum(on_hand) AS "OnHand", sum(reserved) AS "Reserved",
               sum(in_transit) AS "InTransit"
          FROM inventory.stock_balance
         WHERE tenant_id = @Tenant AND product_id = ANY(@Products)
         GROUP BY product_id, warehouse_id
         ORDER BY product_id, warehouse_id
        """;
}
