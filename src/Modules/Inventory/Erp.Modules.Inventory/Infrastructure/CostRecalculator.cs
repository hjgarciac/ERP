using System.Data.Common;
using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Inventory.Application;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>
/// Recalcula el promedio de una llave de costo con <see cref="CostReplay"/>: desde su último cierre, todos sus movimientos en
/// orden de fecha contable. El libro no cambia; los nuevos valores quedan como revaloraciones.
/// <para>
/// Bloquea como un documento (periodo de la empresa y luego la fila de costo), así que mientras recalcula nadie mueve esa
/// llave, y cuando termina el costo vigente es el que habría dado registrar todo en orden.
/// </para>
/// </summary>
internal sealed class CostRecalculator(
    ITenantContext tenant, ICurrentUser user, TimeProvider clock, ITenantConnectionFactory connections,
    IOrganizationDirectory organization, InventoryDbContext db, IIntegrationEventPublisher events) : ICostRecalculator
{
    /// <summary>Después de tantos intentos fallidos queda en <c>failed</c>, para revisión.</summary>
    public const int MaxAttempts = 5;

    public const string Transfer = "transfer";

    /// <summary>Tenants con costos por recalcular o saldos negativos de los que avisar.</summary>
    internal const string PendingSql =
        """
        SELECT 1 FROM inventory.cost_recalculation WHERE tenant_id = $1 AND status = 'pending'
        UNION ALL
        SELECT 1 FROM inventory.stock_balance WHERE tenant_id = $1 AND on_hand < 0
        """;

    private Guid Tenant => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    /// <summary>Los más antiguos primero.</summary>
    public async Task<IReadOnlyList<Guid>> ListPendingAsync(int limit, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var ids = await transaction.Connection.QueryAsync<Guid>(new CommandDefinition(
            """
            SELECT id FROM inventory.cost_recalculation
             WHERE tenant_id = @Tenant AND status = 'pending' ORDER BY created_at, id LIMIT @Limit
            """,
            new { Tenant, Limit = limit }, transaction.Transaction, cancellationToken: cancellationToken));
        return [.. ids];
    }

    /// <returns><c>false</c> si ya no estaba pendiente o lo tiene otro worker.</returns>
    public async Task<bool> RunAsync(Guid recalculationId, CancellationToken cancellationToken)
    {
        // La del DbContext: el aviso de los días revalorados se guarda en el outbox con el mismo commit.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var sql = new SqlSession(transaction.GetDbTransaction(), Tenant, user.UserId, clock.GetUtcNow(), cancellationToken);
        var job = (await sql.RowsAsync(
            """
            SELECT r.cost_id, r.company_id, r.product_id, r.from_date, c.warehouse_id
              FROM inventory.cost_recalculation AS r
              JOIN inventory.product_cost AS c ON c.tenant_id = r.tenant_id AND c.id = r.cost_id
             WHERE r.tenant_id = @Tenant AND r.id = @Id AND r.status = 'pending'
            """,
            new { Tenant, Id = recalculationId },
            r => new Job(recalculationId, r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.Date(3), r.NullableGuid(4)))).SingleOrDefault();
        if (job is null || !await sql.ScalarAsync<bool>(
                "SELECT pg_try_advisory_xact_lock(hashtextextended('inventory:' || @Tenant || ':recalculation:' || @Cost, 0))",
                new { Tenant = Tenant.ToString(), Cost = job.CostId }))
        {
            return false;
        }

        // El mismo orden que un documento: periodo de la empresa, luego la fila de costo.
        await sql.ExecuteAsync(
            "SELECT pg_advisory_xact_lock_shared(hashtextextended('inventory:' || @Tenant || ':period:' || @Company, 0))",
            new { Tenant = Tenant.ToString(), Company = job.CompanyId });
        var current = (await sql.RowsAsync(
            "SELECT quantity FROM inventory.product_cost WHERE tenant_id = @Tenant AND id = @Cost FOR UPDATE",
            new { Tenant, Cost = job.CostId },
            r => r.GetDecimal(0))).Single();

        // Lo que se ve ahora: un recálculo de otra llave puede adelantar la fecha mientras tanto, y entonces sigue pendiente.
        var seen = await sql.ScalarAsync<DateTimeOffset?>(
            "SELECT updated_at FROM inventory.cost_recalculation WHERE tenant_id = @Tenant AND id = @Id",
            new { Tenant, Id = job.Id });

        var start = (await sql.RowsAsync(
            """
            SELECT period_end, quantity, value, average_cost, last_cost FROM inventory.cost_snapshot
             WHERE tenant_id = @Tenant AND cost_id = @Cost AND period_end < @From
             ORDER BY period_end DESC LIMIT 1
            """,
            new { Tenant, Cost = job.CostId, From = job.FromDate },
            r => (Since: (DateOnly?)r.Date(0), State: new CostState(r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4)))))
            .DefaultIfEmpty((Since: null, State: CostState.Empty)).Single();

        var movements = await ReadMovementsAsync(sql, job.CostId, start.Since);
        var external = await ReadExternalPairsAsync(sql, movements);
        var result = CostReplay.Run(start.State, movements, pair => external.TryGetValue(pair, out var value) ? -value : null);
        if (result.State.Quantity != current)
        {
            throw new InvalidOperationException(
                $"La llave de costo {job.CostId} tiene {current} pero sus movimientos suman {result.State.Quantity}.");
        }

        await SaveRevaluationsAsync(sql, job, result.Revaluations);
        await sql.ExecuteAsync(
            """
            UPDATE inventory.product_cost
               SET quantity = @Quantity, value = @Value, average_cost = @Average, last_cost = @Last, recost_from = @RecostFrom::date,
                   updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @Cost
            """,
            new
            {
                Tenant, sql.Now, sql.User, Cost = job.CostId, result.State.Quantity, result.State.Value,
                Average = result.State.AverageCost, Last = result.State.LastCost, RecostFrom = result.UncoveredSince,
            });
        await AlertAsync(sql, job, result.AffectedIssues);
        await CascadeAsync(sql, job, result.Revaluations);
        await sql.ExecuteAsync(
            """
            UPDATE inventory.cost_recalculation
               SET status = 'done', processed_at = @Now, revalued = @Revalued, attempts = attempts + 1, last_error = NULL,
                   updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @Id AND status = 'pending' AND updated_at IS NOT DISTINCT FROM @Seen
            """,
            new { Tenant, sql.Now, sql.User, Id = job.Id, Revalued = result.Revaluations.Count, Seen = seen });
        if (result.Revaluations.Count > 0)
        {
            events.Publish(new StockDaysChanged(await ReadDaysAsync(sql, job, result.Revaluations)));
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Anota el error; al agotar los intentos lo deja <c>failed</c>.</summary>
    public async Task FailAsync(Guid recalculationId, Exception error, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        await transaction.Connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE inventory.cost_recalculation
               SET attempts = attempts + 1, last_error = left(@Error, 1000),
                   status = CASE WHEN attempts + 1 >= @Max THEN 'failed' ELSE status END, updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @Id AND status = 'pending'
            """,
            new { Tenant, Id = recalculationId, Error = error.Message, Max = MaxAttempts, Now = clock.GetUtcNow(), User = user.UserId },
            transaction.Transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Un aviso al día por producto y almacén con saldo negativo, con la fecha de la sucursal.</summary>
    /// <returns>Avisos nuevos.</returns>
    public async Task<int> AlertNegativeStockAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var sql = new SqlSession(transaction.Transaction, Tenant, user.UserId, clock.GetUtcNow(), cancellationToken);
        var negative = await sql.RowsAsync(
            """
            SELECT product_id, warehouse_id, sum(on_hand) FROM inventory.stock_balance
             WHERE tenant_id = @Tenant AND on_hand < 0
             GROUP BY product_id, warehouse_id HAVING sum(on_hand) < 0
            """,
            new { Tenant },
            r => (ProductId: r.GetGuid(0), WarehouseId: r.GetGuid(1), Missing: -r.GetDecimal(2)));
        if (negative.Count == 0)
        {
            return 0;
        }

        var warehouses = await organization.FindWarehousesAsync([.. negative.Select(n => n.WarehouseId).Distinct()], cancellationToken);
        var alerts = negative.Where(n => warehouses.ContainsKey(n.WarehouseId)).ToList();
        var created = await sql.ExecuteAsync(
            $"""
            INSERT INTO inventory.inventory_alert
                   (tenant_id, id, kind, company_id, product_id, warehouse_id, alert_date, affected_movements, amount, created_at, created_by)
            SELECT @Tenant, a.id, '{InventoryAlert.NegativeStock}', a.company_id, a.product_id, a.warehouse_id, a.alert_date, 0, a.amount,
                   @Now, @User
              FROM unnest(@Ids, @Companies, @Products, @Warehouses, @Dates, @Amounts)
                   AS a(id, company_id, product_id, warehouse_id, alert_date, amount)
            ON CONFLICT (tenant_id, kind, product_id, warehouse_id, alert_date) WHERE kind = '{InventoryAlert.NegativeStock}' DO NOTHING
            """,
            new
            {
                Tenant, sql.Now, sql.User, Ids = alerts.Select(_ => Guid.CreateVersion7()).ToArray(),
                Companies = alerts.Select(a => warehouses[a.WarehouseId].CompanyId).ToArray(),
                Products = alerts.Select(a => a.ProductId).ToArray(), Warehouses = alerts.Select(a => a.WarehouseId).ToArray(),
                Dates = alerts.Select(a => warehouses[a.WarehouseId].Today).ToArray(), Amounts = alerts.Select(a => a.Missing).ToArray(),
            });
        await transaction.CommitAsync(cancellationToken);
        return created;
    }

    private static Task<List<CostedMovement>> ReadMovementsAsync(SqlSession sql, Guid costId, DateOnly? since) =>
        sql.RowsAsync(
            $"""
            SELECT {CostMovements.Columns}
              FROM inventory.stock_movement AS m
             WHERE m.tenant_id = @Tenant AND m.cost_id = @Cost AND (@Since::date IS NULL OR m.posting_date > @Since::date)
             ORDER BY m.posting_date, m.id
            """,
            new { sql.Tenant, Cost = costId, Since = since },
            r => CostMovements.Read(r));

    /// <summary>Valor vigente de las salidas de otras llaves de las que vienen sus transferencias.</summary>
    private static async Task<Dictionary<long, decimal>> ReadExternalPairsAsync(SqlSession sql, List<CostedMovement> movements)
    {
        var own = movements.Select(m => m.Id).ToHashSet();
        var pairs = movements.Where(m => m.Basis == CostBasis.Transfer && m.PairId is { } p && !own.Contains(p))
            .Select(m => m.PairId!.Value).Distinct().ToArray();
        if (pairs.Length == 0)
        {
            return [];
        }

        var rows = await sql.RowsAsync(
            $"SELECT m.id, {CostMovements.CurrentValue} FROM inventory.stock_movement AS m WHERE m.tenant_id = @Tenant AND m.id = ANY(@Ids)",
            new { sql.Tenant, Ids = pairs },
            r => (Id: r.GetInt64(0), Value: r.NullableDecimal(1) ?? 0));
        return rows.ToDictionary(r => r.Id, r => r.Value);
    }

    private static Task SaveRevaluationsAsync(SqlSession sql, Job job, IReadOnlyList<Revaluation> revaluations) =>
        revaluations.Count == 0
            ? Task.CompletedTask
            : sql.ExecuteAsync(
                """
                INSERT INTO inventory.cost_revaluation
                       (tenant_id, id, movement_id, cost_id, recalculation_id, posting_date, previous_value, value, unit_cost, created_at, created_by)
                SELECT @Tenant, v.id, v.movement_id, @Cost, @Job, v.posting_date, v.previous_value, v.value, v.unit_cost, @Now, @User
                  FROM unnest(@Ids, @Movements, @Dates, @Previous, @Values, @UnitCosts)
                       AS v(id, movement_id, posting_date, previous_value, value, unit_cost)
                """,
                new
                {
                    sql.Tenant, sql.Now, sql.User, Cost = job.CostId, Job = job.Id,
                    Ids = revaluations.Select(_ => Guid.CreateVersion7()).ToArray(),
                    Movements = revaluations.Select(r => r.Movement.Id).ToArray(),
                    Dates = revaluations.Select(r => r.Movement.PostingDate).ToArray(),
                    Previous = revaluations.Select(r => r.Movement.CurrentValue).ToArray(),
                    Values = revaluations.Select(r => r.Value).ToArray(), UnitCosts = revaluations.Select(r => r.UnitCost).ToArray(),
                });

    private static async Task<IReadOnlyList<StockDay>> ReadDaysAsync(SqlSession sql, Job job, IReadOnlyList<Revaluation> revaluations) =>
        await sql.RowsAsync(
            """
            SELECT DISTINCT warehouse_id, posting_date FROM inventory.stock_movement WHERE tenant_id = @Tenant AND id = ANY(@Ids)
            """,
            new { sql.Tenant, Ids = revaluations.Select(r => r.Movement.Id).ToArray() },
            r => new StockDay(job.CompanyId, r.GetGuid(0), r.Date(1)));

    /// <summary>Cambió el costo de salidas ya registradas: alguien debe revisarlo (y contabilidad, ajustar su costo de ventas).</summary>
    private static Task AlertAsync(SqlSession sql, Job job, IReadOnlyList<Revaluation> affected) =>
        affected.Count == 0
            ? Task.CompletedTask
            : sql.ExecuteAsync(
                $"""
                INSERT INTO inventory.inventory_alert
                       (tenant_id, id, kind, company_id, product_id, warehouse_id, alert_date, affected_movements, amount, created_at, created_by)
                VALUES (@Tenant, @Id, '{InventoryAlert.CostRecalculated}', @Company, @Product, @Warehouse, @Date, @Count, @Amount, @Now, @User)
                """,
                new
                {
                    sql.Tenant, sql.Now, sql.User, Id = Guid.CreateVersion7(), Company = job.CompanyId, Product = job.ProductId,
                    Warehouse = job.WarehouseId, Date = affected.Min(r => r.Movement.PostingDate), affected.Count,

                    // Cuánto más (o menos) costó lo que salió.
                    Amount = -affected.Sum(r => r.Difference),
                });

    /// <summary>Si cambió lo que salió en una transferencia hacia otra llave, esa llave también se recalcula.</summary>
    private static async Task CascadeAsync(SqlSession sql, Job job, IReadOnlyList<Revaluation> revaluations)
    {
        var issues = revaluations.Where(r => r.Movement.QtyBase < 0).Select(r => r.Movement.Id).ToArray();
        if (issues.Length == 0)
        {
            return;
        }

        var targets = await sql.RowsAsync(
            """
            SELECT m.cost_id, m.product_id, m.company_id, min(m.posting_date)
              FROM inventory.stock_movement AS m
             WHERE m.tenant_id = @Tenant AND m.pair_id = ANY(@Issues) AND m.cost_id <> @Cost
             GROUP BY m.cost_id, m.product_id, m.company_id
             ORDER BY m.cost_id
            """,
            new { sql.Tenant, Issues = issues, Cost = job.CostId },
            r => (CostId: r.GetGuid(0), ProductId: r.GetGuid(1), CompanyId: r.GetGuid(2), From: r.Date(3)));
        if (targets.Count == 0)
        {
            return;
        }

        await sql.ExecuteAsync(
            """
            INSERT INTO inventory.cost_recalculation AS r
                   (tenant_id, id, cost_id, product_id, company_id, from_date, reason, status, attempts, created_at, created_by)
            SELECT @Tenant, t.id, t.cost_id, t.product_id, t.company_id, t.from_date, @Reason, 'pending', 0, @Now, @User
              FROM unnest(@Ids, @Costs, @Products, @Companies, @Dates) WITH ORDINALITY
                   AS t(id, cost_id, product_id, company_id, from_date, position)
             ORDER BY t.position
            ON CONFLICT (tenant_id, cost_id) WHERE status = 'pending' DO UPDATE
               SET from_date = least(r.from_date, EXCLUDED.from_date), updated_at = @Now, updated_by = @User
            """,
            new
            {
                sql.Tenant, sql.Now, sql.User, Reason = Transfer, Ids = targets.Select(_ => Guid.CreateVersion7()).ToArray(),
                Costs = targets.Select(t => t.CostId).ToArray(), Products = targets.Select(t => t.ProductId).ToArray(),
                Companies = targets.Select(t => t.CompanyId).ToArray(), Dates = targets.Select(t => t.From).ToArray(),
            });
    }

    private sealed record Job(Guid Id, Guid CostId, Guid CompanyId, Guid ProductId, DateOnly FromDate, Guid? WarehouseId);
}
