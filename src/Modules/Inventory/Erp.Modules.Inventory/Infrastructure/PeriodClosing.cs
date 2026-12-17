using System.Data.Common;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Domain;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>
/// Instantáneas del cierre: saldo y valor por lugar (de ahí arranca el kardex) y estado de cada llave de costo (de ahí arranca
/// el recálculo). Cada una es la anterior más los movimientos del periodo, con su valor vigente; la de costo se recalcula con
/// el mismo algoritmo que el libro, para que el promedio sea exactamente el que tenía la llave ese día.
/// </summary>
internal sealed class PeriodClosing(ITenantContext tenant, ICurrentUser user, TimeProvider clock) : IPeriodClosing
{
    private Guid Tenant => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    public Task LockAsync(Guid companyId, DbTransaction transaction, CancellationToken cancellationToken) =>
        Session(transaction, cancellationToken).ExecuteAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('inventory:' || @Tenant || ':period:' || @Company, 0))",
            new { Tenant = Tenant.ToString(), Company = companyId });

    public async Task<int> CountPendingRecalculationsAsync(
        Guid companyId, DateOnly through, DbTransaction transaction, CancellationToken cancellationToken) =>
        (int)await Session(transaction, cancellationToken).ScalarAsync<long>(
            """
            SELECT count(*) FROM inventory.cost_recalculation
             WHERE tenant_id = @Tenant AND company_id = @Company AND status = 'pending' AND from_date <= @Through
            """,
            new { Tenant, Company = companyId, Through = through });

    public async Task<int> CountPendingAdjustmentsAsync(
        Guid companyId, DateOnly from, DateOnly through, DbTransaction transaction, CancellationToken cancellationToken) =>
        (int)await Session(transaction, cancellationToken).ScalarAsync<long>(
            """
            SELECT count(*) FROM inventory.stock_adjustment
             WHERE tenant_id = @Tenant AND company_id = @Company AND status = 'pending_approval' AND posting_date BETWEEN @From AND @Through
            """,
            new { Tenant, Company = companyId, From = from, Through = through });

    public async Task<int> TakeSnapshotsAsync(
        InventoryPeriod period, DateOnly? previousEnd, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var sql = Session(transaction, cancellationToken);
        var parameters = new { Tenant, Company = period.CompanyId, Previous = previousEnd, End = period.EndsOn };
        var stock = await sql.RowsAsync(
            $"""
            SELECT k.product_id, k.warehouse_id, k.location_id, k.lot_id, sum(k.quantity), sum(k.value)
              FROM (SELECT s.product_id, s.warehouse_id, s.location_id, s.lot_id, s.quantity, s.value
                      FROM inventory.stock_snapshot AS s
                     WHERE s.tenant_id = @Tenant AND s.company_id = @Company AND s.period_end = @Previous::date
                    UNION ALL
                    SELECT m.product_id, m.warehouse_id, m.location_id, m.lot_id, m.qty_base, coalesce({CostMovements.CurrentValue}, 0)
                      FROM inventory.stock_movement AS m
                     WHERE m.tenant_id = @Tenant AND m.company_id = @Company
                       AND (@Previous::date IS NULL OR m.posting_date > @Previous::date) AND m.posting_date <= @End) AS k
             GROUP BY k.product_id, k.warehouse_id, k.location_id, k.lot_id
            HAVING sum(k.quantity) <> 0 OR sum(k.value) <> 0
            """,
            parameters,
            r => (Product: r.GetGuid(0), Warehouse: r.GetGuid(1), Location: r.NullableGuid(2), Lot: r.NullableGuid(3),
                Quantity: r.GetDecimal(4), Value: r.GetDecimal(5)));
        await sql.ExecuteAsync(
            """
            INSERT INTO inventory.stock_snapshot
                   (tenant_id, id, company_id, period_end, product_id, warehouse_id, location_id, lot_id, quantity, value, created_at, created_by)
            SELECT @Tenant, s.id, @Company, @End, s.product_id, s.warehouse_id, s.location_id, s.lot_id, s.quantity, s.value, @Now, @User
              FROM unnest(@Ids, @Products, @Warehouses, @Locations, @Lots, @Quantities, @Values)
                   AS s(id, product_id, warehouse_id, location_id, lot_id, quantity, value)
            """,
            new
            {
                Tenant, Company = period.CompanyId, End = period.EndsOn, sql.Now, sql.User,
                Ids = stock.Select(_ => Guid.CreateVersion7()).ToArray(), Products = stock.Select(s => s.Product).ToArray(),
                Warehouses = stock.Select(s => s.Warehouse).ToArray(), Locations = stock.Select(s => s.Location).ToArray(),
                Lots = stock.Select(s => s.Lot).ToArray(), Quantities = stock.Select(s => s.Quantity).ToArray(),
                Values = stock.Select(s => s.Value).ToArray(),
            });
        return stock.Count + await TakeCostSnapshotsAsync(sql, period, previousEnd);
    }

    public Task DeleteSnapshotsAsync(Guid companyId, DateOnly periodEnd, DbTransaction transaction, CancellationToken cancellationToken) =>
        Session(transaction, cancellationToken).ExecuteAsync(
            """
            DELETE FROM inventory.stock_snapshot WHERE tenant_id = @Tenant AND company_id = @Company AND period_end = @End;
            DELETE FROM inventory.cost_snapshot WHERE tenant_id = @Tenant AND company_id = @Company AND period_end = @End;
            """,
            new { Tenant, Company = companyId, End = periodEnd });

    private async Task<int> TakeCostSnapshotsAsync(SqlSession sql, InventoryPeriod period, DateOnly? previousEnd)
    {
        var parameters = new { Tenant, Company = period.CompanyId, Previous = previousEnd, End = period.EndsOn };
        var starts = (await sql.RowsAsync(
            """
            SELECT cost_id, quantity, value, average_cost, last_cost FROM inventory.cost_snapshot
             WHERE tenant_id = @Tenant AND company_id = @Company AND period_end = @Previous::date
            """,
            parameters,
            r => (Cost: r.GetGuid(0), State: new CostState(r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4)))))
            .ToDictionary(s => s.Cost, s => s.State);
        var movements = (await sql.RowsAsync(
            $"""
            SELECT m.cost_id, {CostMovements.Columns}
              FROM inventory.stock_movement AS m
             WHERE m.tenant_id = @Tenant AND m.company_id = @Company AND m.cost_id IS NOT NULL
               AND (@Previous::date IS NULL OR m.posting_date > @Previous::date) AND m.posting_date <= @End
             ORDER BY m.cost_id, m.posting_date, m.id
            """,
            parameters,
            r => (Cost: r.GetGuid(0), Movement: CostMovements.Read(r, 1))))
            .GroupBy(m => m.Cost, m => m.Movement)
            .ToDictionary(g => g.Key, g => g.ToList());

        var all = movements.Values.SelectMany(m => m).Select(m => m.Id).ToHashSet();
        var pairs = movements.Values.SelectMany(m => m)
            .Where(m => m.Basis == CostBasis.Transfer && m.PairId is { } p && !all.Contains(p)).Select(m => m.PairId!.Value).Distinct().ToArray();
        var external = pairs.Length == 0
            ? []
            : (await sql.RowsAsync(
                $"SELECT m.id, {CostMovements.CurrentValue} FROM inventory.stock_movement AS m WHERE m.tenant_id = @Tenant AND m.id = ANY(@Ids)",
                new { Tenant, Ids = pairs },
                r => (Id: r.GetInt64(0), Value: r.NullableDecimal(1) ?? 0))).ToDictionary(r => r.Id, r => r.Value);

        var states = starts.Keys.Union(movements.Keys).Select(cost => (
            Cost: cost,
            State: movements.TryGetValue(cost, out var own)
                ? CostReplay.Run(starts.GetValueOrDefault(cost, CostState.Empty), own, p => external.TryGetValue(p, out var v) ? -v : null).State
                : starts[cost])).ToList();
        await sql.ExecuteAsync(
            """
            INSERT INTO inventory.cost_snapshot
                   (tenant_id, id, company_id, period_end, cost_id, quantity, value, average_cost, last_cost, created_at, created_by)
            SELECT @Tenant, s.id, @Company, @End, s.cost_id, s.quantity, s.value, s.average_cost, s.last_cost, @Now, @User
              FROM unnest(@Ids, @Costs, @Quantities, @Values, @Averages, @Lasts) AS s(id, cost_id, quantity, value, average_cost, last_cost)
            """,
            new
            {
                Tenant, Company = period.CompanyId, End = period.EndsOn, sql.Now, sql.User,
                Ids = states.Select(_ => Guid.CreateVersion7()).ToArray(), Costs = states.Select(s => s.Cost).ToArray(),
                Quantities = states.Select(s => s.State.Quantity).ToArray(), Values = states.Select(s => s.State.Value).ToArray(),
                Averages = states.Select(s => s.State.AverageCost).ToArray(), Lasts = states.Select(s => s.State.LastCost).ToArray(),
            });
        return states.Count;
    }

    private SqlSession Session(DbTransaction transaction, CancellationToken cancellationToken) =>
        new(transaction, Tenant, user.UserId, clock.GetUtcNow(), cancellationToken);
}
