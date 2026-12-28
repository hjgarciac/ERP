using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Reports.Contracts;
using Erp.Modules.Reports.Domain;
using Erp.Modules.Sales.Contracts;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Reports.Infrastructure;

/// <summary>Suma los días pendientes del tenant actual.</summary>
internal interface ISummaryRefresher
{
    /// <summary>
    /// La primera vez encola todo lo que ya había. Suma hasta que no quede nada o se cumpla <paramref name="budget"/>. Varios a la vez se
    /// reparten los días.
    /// </summary>
    /// <returns>Días sumados.</returns>
    Task<int> RunAsync(TimeSpan budget, CancellationToken cancellationToken);
}

/// <summary>
/// Cada día se suma entero desde el módulo dueño de los datos y reemplaza lo que había: da igual cuántos avisos llegaron, en qué
/// orden o cuántas veces.
/// </summary>
internal sealed partial class SummaryRefresher(
    ITenantConnectionFactory connections, ITenantContext tenant, ISalesSummarySource sales, IStockSummarySource stock, TimeProvider clock,
    ILogger<SummaryRefresher> logger)
    : ISummaryRefresher, IReportSummaries
{
    /// <summary>Días que se leen de la cola en cada vuelta.</summary>
    private const int BatchSize = 200;

    /// <summary>Cada cuánto se anota que el worker sigue al día, sin escribir en cada pasada.</summary>
    internal static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Tenants con días pendientes, sin empezar, o a los que ya les toca que el worker anote que siguen al día (con holgura: la anotación exige
    /// que se haya cumplido el intervalo).
    /// </summary>
    internal static readonly string PendingSql =
        $"""
        SELECT 1 FROM reports.pending_day WHERE tenant_id = $1
        UNION ALL
        SELECT 1 WHERE NOT EXISTS (SELECT 1 FROM reports.summary_state
                                    WHERE tenant_id = $1 AND completed_at IS NOT NULL
                                      AND refreshed_at >= $2 - interval '{(int)HeartbeatInterval.TotalSeconds} seconds')
        """;

    /// <summary>Los movimientos que cuentan como vendido en la rotación.</summary>
    private static readonly string[] SaleKinds = ["sale", "sale_return"];

    private Guid Tenant => tenant.TenantId!.Value;

    public async Task<int> RunAsync(TimeSpan budget, CancellationToken cancellationToken)
    {
        await StartAsync(cancellationToken);
        var startedAt = clock.GetTimestamp();
        var done = 0;
        while (clock.GetElapsedTime(startedAt) < budget)
        {
            var refreshed = 0;
            foreach (var day in await ListPendingAsync(cancellationToken))
            {
                try
                {
                    refreshed += await RefreshAsync(day, cancellationToken) ? 1 : 0;
                }
#pragma warning disable CA1031 // Un día que falla sigue pendiente; los demás no lo esperan.
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    LogDayFailed(logger, ex, day.Kind, day.Day, day.PlaceId);
                }

                if (clock.GetElapsedTime(startedAt) >= budget)
                {
                    break;
                }
            }

            done += refreshed;
            if (refreshed == 0)
            {
                break;
            }
        }

        await FinishAsync(cancellationToken);
        return done;
    }

    public async Task<int> RebuildAsync(CancellationToken cancellationToken)
    {
        await using (var transaction = await connections.BeginTransactionAsync(cancellationToken))
        {
            await transaction.Connection.ExecuteAsync(Command(
                """
                DELETE FROM reports.summary_state WHERE tenant_id = @Tenant;
                DELETE FROM reports.pending_day WHERE tenant_id = @Tenant;
                DELETE FROM reports.sales_product_daily WHERE tenant_id = @Tenant;
                DELETE FROM reports.sales_party_daily WHERE tenant_id = @Tenant;
                DELETE FROM reports.stock_movement_daily WHERE tenant_id = @Tenant;
                DELETE FROM reports.stock_daily WHERE tenant_id = @Tenant;
                """,
                new { Tenant }, transaction, cancellationToken));
            await transaction.CommitAsync(cancellationToken);
        }

        return await RunAsync(TimeSpan.MaxValue, cancellationToken);
    }

    /// <summary>Si es la primera vez, deja pendientes todos los días del histórico.</summary>
    private async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var first = await transaction.Connection.ExecuteAsync(Command(
            """
            INSERT INTO reports.summary_state (tenant_id, started_at, refreshed_at, created_at, created_by) VALUES (@Tenant, @Now, @Now, @Now, @User)
            ON CONFLICT (tenant_id) DO NOTHING
            """,
            new { Tenant, Now = now, User = SystemUser.Id }, transaction, cancellationToken)) == 1;
        if (!first)
        {
            return;
        }

        var sold = await sales.ListDaysAsync(cancellationToken);
        var moved = await stock.ListDaysAsync(cancellationToken);
        await EnqueueAsync(SummaryKind.Sales, [.. sold.Select(d => (d.CompanyId, d.BranchId, d.Day))], now, transaction, cancellationToken);
        await EnqueueAsync(SummaryKind.Stock, [.. moved.Select(d => (d.CompanyId, d.WarehouseId, d.Day))], now, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogStarted(logger, sold.Count + moved.Count, Tenant);
    }

    private Task<int> EnqueueAsync(
        SummaryKind kind, IReadOnlyList<(Guid Company, Guid Place, DateOnly Day)> days, DateTimeOffset now, TenantTransaction transaction,
        CancellationToken cancellationToken) => transaction.Connection.ExecuteAsync(Command(
        """
        INSERT INTO reports.pending_day (tenant_id, kind, company_id, place_id, day, version, requested_at, created_at, created_by)
        SELECT @Tenant, @Kind, d.company_id, d.place_id, d.day, 1, @Now, @Now, @User
          FROM unnest(@Companies, @Places, @Days) AS d (company_id, place_id, day)
         ORDER BY d.company_id, d.place_id, d.day
        ON CONFLICT (tenant_id, kind, company_id, place_id, day) DO UPDATE SET version = pending_day.version + 1
        """,
        new
        {
            Tenant, Kind = (short)kind, Now = now, User = SystemUser.Id, Companies = days.Select(d => d.Company).ToArray(),
            Places = days.Select(d => d.Place).ToArray(), Days = days.Select(d => d.Day).ToArray(),
        },
        transaction, cancellationToken));

    /// <summary>Del más antiguo al más reciente: así el cierre de cada día se calcula una sola vez.</summary>
    private async Task<List<PendingDay>> ListPendingAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        await using var reader = await transaction.Connection.ExecuteReaderAsync(Command(
            """
            SELECT kind, company_id, place_id, day, version, requested_at FROM reports.pending_day
             WHERE tenant_id = @Tenant ORDER BY day, kind, company_id, place_id LIMIT @BatchSize
            """,
            new { Tenant, BatchSize }, transaction, cancellationToken));
        var days = new List<PendingDay>();
        while (await reader.ReadAsync(cancellationToken))
        {
            days.Add(new PendingDay
            {
                Kind = (SummaryKind)reader.GetInt16(0), CompanyId = reader.GetGuid(1), PlaceId = reader.GetGuid(2),
                Day = await reader.GetFieldValueAsync<DateOnly>(3, cancellationToken), Version = reader.GetInt64(4),
                RequestedAt = await reader.GetFieldValueAsync<DateTimeOffset>(5, cancellationToken),
            });
        }

        return days;
    }

    /// <returns><c>false</c> si otro worker lo está sumando o ya lo sumó.</returns>
    private async Task<bool> RefreshAsync(PendingDay day, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var key = new { Tenant, Kind = (short)day.Kind, day.CompanyId, day.PlaceId, day.Day };

        // El candado es de todo el lugar: el cierre de un día depende del anterior. La versión se lee después de tomarlo, en otra
        // instrucción, y antes que los datos: un cambio posterior la sube y el día queda otra vez pendiente.
        var locked = await transaction.Connection.ExecuteScalarAsync<bool>(Command(
            "SELECT pg_try_advisory_xact_lock(hashtextextended(concat_ws(':', 'reports', @Tenant, @Kind, @PlaceId), 0))",
            key, transaction, cancellationToken));
        var version = !locked ? null : await transaction.Connection.ExecuteScalarAsync<long?>(Command(
            """
            SELECT version FROM reports.pending_day
             WHERE tenant_id = @Tenant AND kind = @Kind AND company_id = @CompanyId AND place_id = @PlaceId AND day = @Day
            """,
            key, transaction, cancellationToken));
        if (version is null)
        {
            return false;
        }

        var readAt = clock.GetUtcNow();
        if (day.Kind == SummaryKind.Sales)
        {
            await SaveSalesAsync(day, await sales.ReadDayAsync(new SalesDay(day.CompanyId, day.PlaceId, day.Day), cancellationToken), transaction, cancellationToken);
        }
        else
        {
            await SaveStockAsync(day, await stock.ReadDayAsync(new StockDay(day.CompanyId, day.PlaceId, day.Day), cancellationToken), transaction, cancellationToken);
        }

        var finished = new { key.Tenant, key.Kind, key.CompanyId, key.PlaceId, key.Day, Version = version, ReadAt = readAt };
        await transaction.Connection.ExecuteAsync(Command(
            """
            DELETE FROM reports.pending_day
             WHERE tenant_id = @Tenant AND kind = @Kind AND company_id = @CompanyId AND place_id = @PlaceId AND day = @Day AND version = @Version;
            UPDATE reports.pending_day SET requested_at = @ReadAt
             WHERE tenant_id = @Tenant AND kind = @Kind AND company_id = @CompanyId AND place_id = @PlaceId AND day = @Day;
            """,
            finished, transaction, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task SaveSalesAsync(PendingDay day, SalesDayTotals totals, TenantTransaction transaction, CancellationToken cancellationToken)
    {
        await transaction.Connection.ExecuteAsync(Command(
            """
            DELETE FROM reports.sales_product_daily WHERE tenant_id = @Tenant AND company_id = @CompanyId AND day = @Day AND branch_id = @PlaceId;
            DELETE FROM reports.sales_party_daily WHERE tenant_id = @Tenant AND company_id = @CompanyId AND day = @Day AND branch_id = @PlaceId;
            """,
            new { Tenant, day.CompanyId, day.Day, day.PlaceId }, transaction, cancellationToken));
        var (now, user, products, parties) = (clock.GetUtcNow(), SystemUser.Id, totals.Products, totals.Parties);
        await transaction.Connection.ExecuteAsync(Command(
            """
            INSERT INTO reports.sales_product_daily
                   (tenant_id, company_id, day, branch_id, product_id, quantity, discount, net, tax, total, created_at, created_by)
            SELECT @Tenant, @CompanyId, @Day, @PlaceId, r.*, @Now, @User
              FROM unnest(@Ids, @Quantities, @Discounts, @Nets, @Taxes, @Totals) AS r
            """,
            new
            {
                Tenant, day.CompanyId, day.Day, day.PlaceId, Now = now, User = user, Ids = products.Select(p => p.ProductId ?? Guid.Empty).ToArray(),
                Quantities = products.Select(p => p.Quantity).ToArray(), Discounts = products.Select(p => p.Discount).ToArray(),
                Nets = products.Select(p => p.Net).ToArray(), Taxes = products.Select(p => p.Tax).ToArray(),
                Totals = products.Select(p => p.Total).ToArray(),
            },
            transaction, cancellationToken));
        await transaction.Connection.ExecuteAsync(Command(
            """
            INSERT INTO reports.sales_party_daily
                   (tenant_id, company_id, day, branch_id, salesperson_id, customer_id, documents, net, tax, total, created_at, created_by)
            SELECT @Tenant, @CompanyId, @Day, @PlaceId, r.*, @Now, @User
              FROM unnest(@Salespeople, @Customers, @Documents, @Nets, @Taxes, @Totals) AS r
            """,
            new
            {
                Tenant, day.CompanyId, day.Day, day.PlaceId, Now = now, User = user,
                Salespeople = parties.Select(p => p.SalespersonId ?? Guid.Empty).ToArray(),
                Customers = parties.Select(p => p.PartyId ?? Guid.Empty).ToArray(), Documents = parties.Select(p => p.Documents).ToArray(),
                Nets = parties.Select(p => p.Net).ToArray(), Taxes = parties.Select(p => p.Tax).ToArray(),
                Totals = parties.Select(p => p.Total).ToArray(),
            },
            transaction, cancellationToken));
    }

    private async Task SaveStockAsync(
        PendingDay day, IReadOnlyList<StockDayMovement> movements, TenantTransaction transaction, CancellationToken cancellationToken)
    {
        var (now, user) = (clock.GetUtcNow(), SystemUser.Id);
        var before = (await transaction.Connection.QueryAsync<StockNet>(Command(
            """
            WITH old AS (
                DELETE FROM reports.stock_movement_daily
                 WHERE tenant_id = @Tenant AND company_id = @CompanyId AND day = @Day AND warehouse_id = @PlaceId
                RETURNING product_id, kind, quantity_in - quantity_out AS quantity, value_in - value_out AS value)
            SELECT product_id AS ProductId, sum(quantity) AS Quantity, sum(value) AS Value,
                   coalesce(-sum(quantity) FILTER (WHERE kind = ANY(@SaleKinds)), 0) AS SoldQuantity,
                   coalesce(-sum(value) FILTER (WHERE kind = ANY(@SaleKinds)), 0) AS SoldCost
              FROM old GROUP BY product_id
            """,
            new { Tenant, day.CompanyId, day.Day, day.PlaceId, SaleKinds }, transaction, cancellationToken))).ToDictionary(n => n.ProductId);
        await transaction.Connection.ExecuteAsync(Command(
            """
            INSERT INTO reports.stock_movement_daily
                   (tenant_id, company_id, day, warehouse_id, product_id, kind, movements, quantity_in, quantity_out, value_in, value_out,
                    created_at, created_by)
            SELECT @Tenant, @CompanyId, @Day, @PlaceId, r.*, @Now, @User
              FROM unnest(@Products, @Kinds, @Counts, @QuantitiesIn, @QuantitiesOut, @ValuesIn, @ValuesOut) AS r
            """,
            new
            {
                Tenant, day.CompanyId, day.Day, day.PlaceId, Now = now, User = user, Products = movements.Select(m => m.ProductId).ToArray(),
                Kinds = movements.Select(m => m.Kind).ToArray(), Counts = movements.Select(m => m.Movements).ToArray(),
                QuantitiesIn = movements.Select(m => m.QuantityIn).ToArray(), QuantitiesOut = movements.Select(m => m.QuantityOut).ToArray(),
                ValuesIn = movements.Select(m => m.ValueIn).ToArray(), ValuesOut = movements.Select(m => m.ValueOut).ToArray(),
            },
            transaction, cancellationToken));

        // Los movimientos no se borran: un producto que ya estaba en el día sigue estando.
        var changes = movements.GroupBy(m => m.ProductId)
            .Select(g => (Now: StockNet.Of(g.Key, [.. g]), Before: before.GetValueOrDefault(g.Key)))
            .Where(c => c.Now != c.Before)
            .ToList();
        if (changes.Count == 0)
        {
            return;
        }

        var closing = new
        {
            Tenant, day.CompanyId, day.PlaceId, day.Day, Now = now, User = user,
            Added = changes.Where(c => c.Before is null).Select(c => c.Now.ProductId).ToArray(),
            Products = changes.Select(c => c.Now.ProductId).ToArray(),
            Quantities = changes.Select(c => c.Now.Quantity - (c.Before?.Quantity ?? 0)).ToArray(),
            Values = changes.Select(c => c.Now.Value - (c.Before?.Value ?? 0)).ToArray(),
            Sold = changes.Select(c => c.Now.SoldQuantity - (c.Before?.SoldQuantity ?? 0)).ToArray(),
            Costs = changes.Select(c => c.Now.SoldCost - (c.Before?.SoldCost ?? 0)).ToArray(),
        };

        // El día entra en la cadena con el cierre anterior; después lo que cambió se suma a ese cierre y a todos los que siguen. En los
        // acumulados por días pesa los días que han pasado desde entonces.
        await transaction.Connection.ExecuteAsync(Command(
            """
            UPDATE reports.stock_daily SET valid_to = @Day, updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND company_id = @CompanyId AND warehouse_id = @PlaceId AND product_id = ANY(@Added)
               AND day < @Day AND valid_to > @Day;
            INSERT INTO reports.stock_daily
                   (tenant_id, company_id, warehouse_id, product_id, day, valid_to, net_quantity, net_value, quantity, value,
                    quantity_days, value_days, sold_quantity, sold_cost, created_at, created_by)
            SELECT @Tenant, @CompanyId, @PlaceId, a.product_id, @Day, coalesce(n.day, 'infinity'), 0, 0, coalesce(p.quantity, 0),
                   coalesce(p.value, 0), coalesce(p.quantity_days + p.quantity * (@Day - p.day), 0),
                   coalesce(p.value_days + p.value * (@Day - p.day), 0), coalesce(p.sold_quantity, 0), coalesce(p.sold_cost, 0), @Now, @User
              FROM unnest(@Added) AS a (product_id)
              LEFT JOIN LATERAL (
                   SELECT d.day, d.quantity, d.value, d.quantity_days, d.value_days, d.sold_quantity, d.sold_cost FROM reports.stock_daily AS d
                    WHERE d.tenant_id = @Tenant AND d.company_id = @CompanyId AND d.warehouse_id = @PlaceId AND d.product_id = a.product_id
                      AND d.day < @Day
                    ORDER BY d.day DESC LIMIT 1) AS p ON TRUE
              LEFT JOIN LATERAL (
                   SELECT d.day FROM reports.stock_daily AS d
                    WHERE d.tenant_id = @Tenant AND d.company_id = @CompanyId AND d.warehouse_id = @PlaceId AND d.product_id = a.product_id
                      AND d.day > @Day
                    ORDER BY d.day LIMIT 1) AS n ON TRUE;
            """,
            closing, transaction, cancellationToken));
        await transaction.Connection.ExecuteAsync(Command(
            """
            UPDATE reports.stock_daily AS d
               SET quantity = d.quantity + c.quantity, value = d.value + c.value, updated_at = @Now, updated_by = @User,
                   net_quantity = d.net_quantity + CASE WHEN d.day = @Day THEN c.quantity ELSE 0 END,
                   net_value = d.net_value + CASE WHEN d.day = @Day THEN c.value ELSE 0 END,
                   quantity_days = d.quantity_days + c.quantity * (d.day - @Day), value_days = d.value_days + c.value * (d.day - @Day),
                   sold_quantity = d.sold_quantity + c.sold, sold_cost = d.sold_cost + c.cost
              FROM unnest(@Products, @Quantities, @Values, @Sold, @Costs) AS c (product_id, quantity, value, sold, cost)
             WHERE d.tenant_id = @Tenant AND d.company_id = @CompanyId AND d.warehouse_id = @PlaceId AND d.product_id = c.product_id AND d.day >= @Day
            """,
            closing, transaction, cancellationToken));
    }

    private async Task FinishAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var now = clock.GetUtcNow();
        await transaction.Connection.ExecuteAsync(Command(
            """
            UPDATE reports.summary_state AS s
               SET completed_at = coalesce(s.completed_at, @Now), refreshed_at = @Now, updated_at = @Now
             WHERE s.tenant_id = @Tenant AND (s.completed_at IS NULL OR s.refreshed_at < @Before)
               AND NOT EXISTS (SELECT 1 FROM reports.pending_day AS p
                                WHERE p.tenant_id = @Tenant AND (s.completed_at IS NOT NULL OR p.requested_at <= s.started_at))
            """,
            new { Tenant, Now = now, Before = now - HeartbeatInterval }, transaction, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    private static CommandDefinition Command(
        string sql, object parameters, TenantTransaction transaction, CancellationToken cancellationToken) =>
        new(sql, parameters, transaction.Transaction, cancellationToken: cancellationToken);

    /// <summary>Lo que un día le cambia a un producto en un almacén. De lo vendido se resta lo devuelto.</summary>
    private sealed record StockNet(Guid ProductId, decimal Quantity, decimal Value, decimal SoldQuantity, decimal SoldCost)
    {
        public static StockNet Of(Guid productId, IReadOnlyCollection<StockDayMovement> movements)
        {
            var sales = movements.Where(m => SaleKinds.Contains(m.Kind)).ToList();
            return new StockNet(
                productId, movements.Sum(m => m.QuantityIn - m.QuantityOut), movements.Sum(m => m.ValueIn - m.ValueOut),
                sales.Sum(m => m.QuantityOut - m.QuantityIn), sales.Sum(m => m.ValueOut - m.ValueIn));
        }
    }

    [LoggerMessage(EventId = 6001, Level = LogLevel.Information, Message = "Se van a resumir {Days} días del histórico del tenant {TenantId}.")]
    private static partial void LogStarted(ILogger logger, int days, Guid tenantId);

    [LoggerMessage(EventId = 6002, Level = LogLevel.Error, Message = "No se pudo resumir {Kind} del {Day} en {PlaceId}; se reintentará.")]
    private static partial void LogDayFailed(ILogger logger, Exception exception, SummaryKind kind, DateOnly day, Guid placeId);
}
