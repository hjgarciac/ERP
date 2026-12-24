using System.Globalization;
using System.Text;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>Movimiento del kardex con el saldo que deja.</summary>
/// <param name="QtyBase">Con signo, en la unidad base.</param>
/// <param name="Value">Valor vigente, con signo (incluye revaloraciones).</param>
internal sealed record KardexLine(
    long MovementId, DateOnly PostingDate, string Kind, string SourceType, Guid SourceId, Guid? LocationId, string? LotNumber,
    decimal QtyBase, decimal Value, decimal UnitCost, decimal BalanceQuantity, decimal BalanceValue);

/// <param name="OpeningQuantity">Saldo antes de la primera línea de esta página.</param>
/// <param name="SnapshotEnd">Cierre del que arrancó el saldo inicial; <c>null</c> = desde el primer movimiento.</param>
internal sealed record KardexPage(
    decimal OpeningQuantity, decimal OpeningValue, DateOnly? SnapshotEnd, IReadOnlyList<KardexLine> Lines, string? NextCursor);

/// <summary>Consultas de pantalla de los documentos, del kardex y de los costos, limitadas a lo que el usuario alcanza.</summary>
internal sealed class DocumentQueries(
    InventoryDbContext db, ITenantContext tenant, IAccessControl access, IOrganizationDirectory organization)
{
    private static readonly Keyset<StockAdjustment> NewestAdjustments = Keyset.For<StockAdjustment>().Unique(a => a.Id, descending: true);
    private static readonly Keyset<StockCount> NewestCounts = Keyset.For<StockCount>().Unique(c => c.Id, descending: true);
    private static readonly Keyset<StockTransfer> NewestTransfers = Keyset.For<StockTransfer>().Unique(t => t.Id, descending: true);
    private static readonly Keyset<InventoryAlert> NewestAlerts = Keyset.For<InventoryAlert>().Unique(a => a.Id, descending: true);

    /// <summary>
    /// Kardex de un producto en un almacén entre dos fechas: saldo inicial desde la última instantánea de cierre anterior a
    /// <paramref name="from"/> más los movimientos que siguen, y cada movimiento con el saldo que deja.
    /// </summary>
    public async Task<Result<KardexPage>> KardexAsync(
        Guid productId, Guid warehouseId, DateOnly from, DateOnly to, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(
            InventoryPermissions.KardexRead, new DataScopeRef(DataScopeKind.Warehouse, warehouseId), cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<KardexPage>(allowed.Error);
        }

        if (!(await organization.FindWarehousesAsync([warehouseId], cancellationToken)).TryGetValue(warehouseId, out var warehouse))
        {
            return Result.Failure<KardexPage>(InventoryErrors.WarehouseNotFound);
        }

        if (to < from)
        {
            return Result.Failure<KardexPage>(InventoryDocumentErrors.PeriodInvalid);
        }

        if (!TryDecode(page.Cursor, out var after))
        {
            return Result.Failure<KardexPage>(PaginationErrors.CursorInvalid);
        }

        var limit = page.Limit ?? PageRequest.DefaultLimit;
        if (limit is < 1 or > PageRequest.MaxLimit)
        {
            return Result.Failure<KardexPage>(PaginationErrors.LimitInvalid.With("max", PageRequest.MaxLimit));
        }

        return Result.Success(await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var sql = new SqlSession(db.Database.CurrentTransaction!.GetDbTransaction(), Guid.Empty, Guid.Empty, default, ct);
                var parameters = new
                {
                    Tenant = tenant.TenantId!.Value, Product = productId, Warehouse = warehouseId, Company = warehouse.CompanyId, From = from, To = to,
                    AfterDate = after?.Date ?? from, AfterId = after?.Id ?? 0L, Limit = limit + 1,
                };
                var snapshotEnd = await sql.ScalarAsync<DateTime?>(
                    """
                    SELECT max(ends_on)::timestamp FROM inventory.inventory_period
                     WHERE tenant_id = @Tenant AND company_id = @Company AND status = 'closed' AND ends_on < @From
                    """,
                    parameters);
                var since = snapshotEnd is { } end ? DateOnly.FromDateTime(end) : (DateOnly?)null;
                var opening = (await sql.RowsAsync(
                    $"""
                    SELECT coalesce(sum(k.quantity), 0), coalesce(sum(k.value), 0)
                      FROM (SELECT s.quantity, s.value FROM inventory.stock_snapshot AS s
                             WHERE s.tenant_id = @Tenant AND s.company_id = @Company AND s.period_end = @Since::date
                               AND s.product_id = @Product AND s.warehouse_id = @Warehouse
                            UNION ALL
                            SELECT m.qty_base, coalesce({CostMovements.CurrentValue}, 0) FROM inventory.stock_movement AS m
                             WHERE m.tenant_id = @Tenant AND m.product_id = @Product AND m.warehouse_id = @Warehouse
                               AND (@Since::date IS NULL OR m.posting_date > @Since::date)
                               AND (m.posting_date, m.id) <= (@AfterDate::date, @AfterId)) AS k
                    """,
                    new
                    {
                        parameters.Tenant, parameters.Company, parameters.Product, parameters.Warehouse, Since = since,
                        parameters.AfterDate, parameters.AfterId,
                    },
                    r => (Quantity: r.GetDecimal(0), Value: r.GetDecimal(1)))).Single();
                var rows = await sql.RowsAsync(
                    $"""
                    SELECT m.id, m.posting_date, m.kind, m.source_type, m.source_id, m.location_id, l.number, m.qty_base,
                           coalesce({CostMovements.CurrentValue}, 0)
                      FROM inventory.stock_movement AS m
                      LEFT JOIN inventory.lot AS l ON l.tenant_id = m.tenant_id AND l.product_id = m.product_id AND l.id = m.lot_id
                     WHERE m.tenant_id = @Tenant AND m.product_id = @Product AND m.warehouse_id = @Warehouse
                       AND m.posting_date BETWEEN @From AND @To AND (m.posting_date, m.id) > (@AfterDate::date, @AfterId)
                     ORDER BY m.posting_date, m.id
                     LIMIT @Limit
                    """,
                    parameters,
                    r => (Id: r.GetInt64(0), Date: r.Date(1), Kind: r.GetString(2), SourceType: r.GetString(3), SourceId: r.GetGuid(4),
                        Location: r.NullableGuid(5), Lot: r.NullableString(6), Quantity: r.GetDecimal(7), Value: r.GetDecimal(8)));
                var (quantity, value) = opening;
                var lines = new List<KardexLine>();
                foreach (var row in rows.Take(limit))
                {
                    (quantity, value) = (quantity + row.Quantity, value + row.Value);
                    lines.Add(new KardexLine(
                        row.Id, row.Date, row.Kind, row.SourceType, row.SourceId, row.Location, row.Lot, row.Quantity, row.Value,
                        CostRounding.UnitCostOf(row.Value, row.Quantity), quantity, value));
                }

                return new KardexPage(
                    opening.Quantity, opening.Value, since, lines, rows.Count > limit ? Encode(lines[^1].PostingDate, lines[^1].MovementId) : null);
            },
            cancellationToken));
    }

    /// <param name="branchId">Solo los de los almacenes de esa sucursal, activos o no.</param>
    public async Task<CursorPage<StockAdjustment>> ListAdjustmentsAsync(
        Guid? branchId, Guid? warehouseId, AdjustmentStatus? status, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await AnyOfAsync(DataScopeKind.Warehouse, cancellationToken, InventoryPermissions.AdjustmentCreate, InventoryPermissions.AdjustmentApprove);
        // Con seguimiento: la versión (xmin) es una propiedad sombra y sin él la respuesta saldría con 0.
        var query = db.Adjustments.WhereInScope(allowed, a => a.WarehouseId);
        if (branchId is { } branch)
        {
            var warehouses = await organization.ListBranchWarehousesAsync(branch, cancellationToken);
            query = query.Where(a => warehouses.Contains(a.WarehouseId));
        }

        query = warehouseId is null ? query : query.Where(a => a.WarehouseId == warehouseId);
        query = status is null ? query : query.Where(a => a.Status == status);
        return await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(NewestAdjustments, page, ct), cancellationToken);
    }

    public async Task<CursorPage<StockCount>> ListCountsAsync(
        Guid? warehouseId, CountStatus? status, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await AnyOfAsync(DataScopeKind.Warehouse, cancellationToken, InventoryPermissions.CountManage, InventoryPermissions.CountCapture);
        // Con seguimiento, por la versión: ver ListAdjustmentsAsync.
        var query = db.Counts.IgnoreAutoIncludes().WhereInScope(allowed, c => c.WarehouseId);
        query = warehouseId is null ? query : query.Where(c => c.WarehouseId == warehouseId);
        query = status is null ? query : query.Where(c => c.Status == status);
        return await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(NewestCounts, page, ct), cancellationToken);
    }

    /// <summary>Las que salen de un almacén donde puede despachar o llegan a uno donde puede recibir.</summary>
    public async Task<CursorPage<StockTransfer>> ListTransfersAsync(
        Guid? warehouseId, TransferStatus? status, PageRequest page, CancellationToken cancellationToken)
    {
        var dispatch = await access.GetAllowedScopesAsync(InventoryPermissions.TransferDispatch, DataScopeKind.Warehouse, cancellationToken);
        var receive = await access.GetAllowedScopesAsync(InventoryPermissions.TransferReceive, DataScopeKind.Warehouse, cancellationToken);
        // Con seguimiento, por la versión: ver ListAdjustmentsAsync.
        var query = db.Transfers.AsSplitQuery();
        if (!dispatch.All && !receive.All)
        {
            var (origins, destinations) = (dispatch.Ids.ToList(), receive.Ids.ToList());
            query = query.Where(t => origins.Contains(t.OriginWarehouseId) || destinations.Contains(t.DestinationWarehouseId));
        }

        query = warehouseId is null ? query : query.Where(t => t.OriginWarehouseId == warehouseId || t.DestinationWarehouseId == warehouseId);
        query = status is null ? query : query.Where(t => t.Status == status);
        return await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(NewestTransfers, page, ct), cancellationToken);
    }

    public async Task<CursorPage<InventoryAlert>> ListAlertsAsync(bool includeAcknowledged, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(InventoryPermissions.KardexRead, DataScopeKind.Company, cancellationToken);
        var query = db.Alerts.AsNoTracking().WhereInScope(allowed, a => a.CompanyId);
        query = includeAcknowledged ? query : query.Where(a => a.AcknowledgedAt == null);
        return await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(NewestAlerts, page, ct), cancellationToken);
    }

    /// <summary>Costo promedio vigente del producto en cada empresa (o almacén) que alcanza.</summary>
    public async Task<IReadOnlyList<ProductCost>> ListCostsAsync(Guid productId, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(InventoryPermissions.KardexRead, DataScopeKind.Company, cancellationToken);
        var query = db.Costs.AsNoTracking().WhereInScope(allowed, c => c.CompanyId).Where(c => c.ProductId == productId);
        return await db.ExecuteInTenantTransactionAsync<IReadOnlyList<ProductCost>>(
            async ct => await query.OrderBy(c => c.CompanyId).ThenBy(c => c.WarehouseId).ToListAsync(ct), cancellationToken);
    }

    private async Task<AllowedScopes> AnyOfAsync(DataScopeKind kind, CancellationToken cancellationToken, params string[] permissions)
    {
        var ids = new HashSet<Guid>();
        foreach (var permission in permissions)
        {
            var allowed = await access.GetAllowedScopesAsync(permission, kind, cancellationToken);
            if (allowed.All)
            {
                return AllowedScopes.Everything;
            }

            ids.UnionWith(allowed.Ids);
        }

        return AllowedScopes.Only(ids);
    }

    private static string Encode(DateOnly date, long id) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(
            $"{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}|{id.ToString(CultureInfo.InvariantCulture)}"));

    private static bool TryDecode(string? cursor, out (DateOnly Date, long Id)? after)
    {
        after = null;
        if (string.IsNullOrEmpty(cursor))
        {
            return true;
        }

        try
        {
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|');
            if (parts.Length == 2 &&
                DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) &&
                long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                after = (date, id);
                return true;
            }
        }
        catch (FormatException)
        {
            // Cursor manipulado.
        }

        return false;
    }

}
