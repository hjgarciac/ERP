using System.Runtime.CompilerServices;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Reports.Domain;

namespace Erp.Modules.Reports.Infrastructure;

/// <summary>Qué tan al día está lo que se muestra.</summary>
/// <param name="DataAsOf">Hasta cuándo llegan los datos si van retrasados; <c>null</c> si están al día.</param>
/// <param name="Building">Aún se está resumiendo el histórico: los datos están incompletos.</param>
internal sealed record Freshness(DateTimeOffset? DataAsOf, bool Building);

/// <param name="Totals">Solo en la primera página.</param>
internal sealed record SummaryPage<TRow, TTotals>(IReadOnlyList<TRow> Rows, string? NextCursor, TTotals? Totals, Freshness Freshness)
    where TTotals : class;

/// <param name="Places">Sucursales o almacenes; <c>null</c> = todos.</param>
internal sealed record SummaryFilter(Guid CompanyId, IReadOnlyCollection<Guid>? Places, DateOnly From, DateOnly To);

internal enum SalesGrouping
{
    Day = 1,
    Month = 2,
    Salesperson = 3,
    Customer = 4,
    Product = 5,
}

/// <summary>Una fila de ventas: tiene <see cref="Period"/> o <see cref="Id"/> según cómo se agrupe.</summary>
/// <param name="Period"><c>2026-01-31</c> o <c>2026-01</c>.</param>
/// <param name="Documents">Facturas y tiquetes; cero en las ventas por producto.</param>
/// <param name="Quantity">Solo por producto, en su unidad base.</param>
internal sealed record SalesRow(
    string Period, Guid Id, long Documents, decimal Quantity, decimal Discount, decimal Net, decimal Tax, decimal Total);

internal sealed record SalesTotals(long Rows, long Documents, decimal Discount, decimal Net, decimal Tax, decimal Total);

internal sealed record ValuationRow(Guid Id, decimal Quantity, decimal Value);

internal sealed record ValuationTotals(long Rows, decimal Value);

/// <param name="Kind">Tipo de movimiento; vacío si se agrupa por producto.</param>
/// <param name="Id">Producto; vacío si se agrupa por tipo.</param>
internal sealed record MovementRow(
    string Kind, Guid Id, long Movements, decimal QuantityIn, decimal QuantityOut, decimal ValueIn, decimal ValueOut, decimal Moved);

internal sealed record MovementTotals(long Rows, long Movements, decimal ValueIn, decimal ValueOut);

/// <param name="Sold">Cantidad vendida menos devuelta.</param>
/// <param name="Cost">Costo de lo vendido.</param>
/// <param name="AverageQuantity">Promedio diario de existencias en el periodo.</param>
/// <param name="Turnover">Costo de lo vendido entre el valor promedio; cero si no hubo existencias.</param>
internal sealed record TurnoverRow(Guid Id, decimal Sold, decimal Cost, decimal AverageQuantity, decimal AverageValue, decimal Turnover);

internal sealed record TurnoverTotals(long Rows, decimal Cost, decimal AverageValue, decimal Turnover);

internal sealed record SalesIndicators(
    decimal Today, long TodayDocuments, decimal Yesterday, decimal Month, long MonthDocuments, decimal PreviousMonth);

/// <summary>Reportes que salen de las tablas de resumen: su costo depende de los días y los productos, no de los documentos.</summary>
internal sealed class SummaryReports(IReportConnectionFactory reports, ITenantContext tenant, TimeProvider clock)
{
    /// <summary>Un worker sano anota que está al día cada <see cref="SummaryRefresher.HeartbeatInterval"/>.</summary>
    private static readonly TimeSpan HeartbeatTolerance = 3 * SummaryRefresher.HeartbeatInterval;

    /// <summary>Un día recién vendido espera la siguiente pasada: eso no es ir retrasado.</summary>
    private static readonly TimeSpan PendingTolerance = TimeSpan.FromMinutes(2);

    private static readonly Keyset<SalesRow> ByPeriod = Keyset.For<SalesRow>().Unique(r => r.Period, "period");
    private static readonly Keyset<SalesRow> ByTotal = Keyset.For<SalesRow>().Descending(r => r.Total, "total").Unique(r => r.Id, "id");
    private static readonly Keyset<ValuationRow> ByValue = Keyset.For<ValuationRow>().Descending(r => r.Value, "value").Unique(r => r.Id, "id");
    private static readonly Keyset<MovementRow> ByKind = Keyset.For<MovementRow>().Unique(r => r.Kind, "kind");
    private static readonly Keyset<MovementRow> ByMoved = Keyset.For<MovementRow>().Descending(r => r.Moved, "moved").Unique(r => r.Id, "id");
    private static readonly Keyset<TurnoverRow> Fastest = Keyset.For<TurnoverRow>().Descending(r => r.Turnover, "turnover").Unique(r => r.Id, "id");
    private static readonly Keyset<TurnoverRow> Slowest = Keyset.For<TurnoverRow>().Ascending(r => r.Turnover, "turnover").Unique(r => r.Id, "id");

    // ---------- Ventas ----------

    public Task<SummaryPage<SalesRow, SalesTotals>> SalesAsync(
        SalesGrouping grouping, SummaryFilter filter, Guid? salespersonId, Guid? customerId, PageRequest page, CancellationToken cancellationToken) =>
        PageAsync<SalesRow, SalesTotals>(
            SummaryKind.Sales, SalesQuery(grouping, filter, salespersonId, customerId), """
            count(*) AS Rows, coalesce(sum(documents), 0)::bigint AS Documents, coalesce(sum(discount), 0) AS Discount,
                   coalesce(sum(net), 0) AS Net, coalesce(sum(tax), 0) AS Tax, coalesce(sum(total), 0) AS Total
            """,
            filter.CompanyId, page, cancellationToken);

    public IAsyncEnumerable<SalesRow> StreamSalesAsync(
        SalesGrouping grouping, SummaryFilter filter, Guid? salespersonId, Guid? customerId, CancellationToken cancellationToken) =>
        StreamAsync(SalesQuery(grouping, filter, salespersonId, customerId), cancellationToken);

    private Source<SalesRow> SalesQuery(SalesGrouping grouping, SummaryFilter filter, Guid? salespersonId, Guid? customerId)
    {
        if (grouping == SalesGrouping.Product)
        {
            return new Source<SalesRow>(
                ByTotal,
                "''::text AS period, id, 0::bigint AS documents, quantity, discount, net, tax, total",
                $"""
                SELECT product_id AS id, sum(quantity) AS quantity, sum(discount) AS discount, sum(net) AS net, sum(tax) AS tax, sum(total) AS total,
                       0 AS documents
                  FROM reports.sales_product_daily WHERE {Where("branch_id")} GROUP BY product_id
                """,
                Parameters(filter));
        }

        var (key, order) = grouping switch
        {
            SalesGrouping.Day => ("to_char(day, 'YYYY-MM-DD')", ByPeriod),
            SalesGrouping.Month => ("to_char(day, 'YYYY-MM')", ByPeriod),
            SalesGrouping.Salesperson => ("salesperson_id", ByTotal),
            _ => ("customer_id", ByTotal),
        };
        var byPeriod = order == ByPeriod;
        return new Source<SalesRow>(
            order,
            $"{(byPeriod ? "period" : "''::text AS period")}, {(byPeriod ? "'00000000-0000-0000-0000-000000000000'::uuid AS id" : "id")}, " +
            "documents, 0::numeric AS quantity, discount, net, tax, total",
            $"""
            SELECT {key} AS {(byPeriod ? "period" : "id")}, sum(documents)::bigint AS documents, 0::numeric AS discount, sum(net) AS net,
                   sum(tax) AS tax, sum(total) AS total
              FROM reports.sales_party_daily
             WHERE {Where("branch_id")} AND (@Salesperson::uuid IS NULL OR salesperson_id = @Salesperson::uuid)
               AND (@Customer::uuid IS NULL OR customer_id = @Customer::uuid)
             GROUP BY 1
            """,
            Parameters(filter, salespersonId, customerId));
    }

    /// <summary>Ventas de hoy y de lo que va del mes, cada una con el tramo anterior con el que se compara.</summary>
    public async Task<(SalesIndicators Sales, Freshness Freshness)> SalesIndicatorsAsync(
        Guid companyId, IReadOnlyCollection<Guid>? branches, DateOnly today, CancellationToken cancellationToken)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        await using var connection = await reports.OpenAsync(cancellationToken);
        var found = await connection.SingleAsync<SalesIndicators>(
            $"""
            SELECT coalesce(sum(total) FILTER (WHERE day = @Today), 0) AS Today,
                   coalesce(sum(documents) FILTER (WHERE day = @Today), 0)::bigint AS TodayDocuments,
                   coalesce(sum(total) FILTER (WHERE day = @Today - 1), 0) AS Yesterday,
                   coalesce(sum(total) FILTER (WHERE day >= @Month), 0) AS Month,
                   coalesce(sum(documents) FILTER (WHERE day >= @Month), 0)::bigint AS MonthDocuments,
                   coalesce(sum(total) FILTER (WHERE day <= @PreviousTo), 0) AS PreviousMonth
              FROM reports.sales_party_daily WHERE {Where("branch_id")}
            """,
            new
            {
                Tenant = tenant.TenantId!.Value, Company = companyId, Places = branches?.ToArray(), From = month.AddMonths(-1), To = today,
                Today = today, Month = month, PreviousTo = today.AddMonths(-1),
            },
            cancellationToken);
        return (found, await FreshnessAsync(connection, SummaryKind.Sales, companyId, cancellationToken));
    }

    // ---------- Existencias ----------

    /// <summary>Existencias y valor al cierre de <see cref="SummaryFilter.To"/>, por producto o por almacén.</summary>
    public Task<SummaryPage<ValuationRow, ValuationTotals>> ValuationAsync(
        bool byWarehouse, SummaryFilter filter, PageRequest page, CancellationToken cancellationToken) =>
        PageAsync<ValuationRow, ValuationTotals>(
            SummaryKind.Stock, ValuationQuery(byWarehouse, filter), "count(*) AS Rows, coalesce(sum(value), 0) AS Value",
            filter.CompanyId, page, cancellationToken);

    public IAsyncEnumerable<ValuationRow> StreamValuationAsync(bool byWarehouse, SummaryFilter filter, CancellationToken cancellationToken) =>
        StreamAsync(ValuationQuery(byWarehouse, filter), cancellationToken);

    private Source<ValuationRow> ValuationQuery(bool byWarehouse, SummaryFilter filter) => new(
        ByValue,
        "id, quantity, value",
        $"""
        SELECT last.{(byWarehouse ? "warehouse_id" : "product_id")} AS id, sum(closing.quantity) AS quantity, sum(closing.value) AS value
          FROM reports.stock_daily AS last
         CROSS JOIN LATERAL (
               SELECT d.quantity, d.value FROM reports.stock_daily AS d
                WHERE d.tenant_id = last.tenant_id AND d.company_id = last.company_id AND d.warehouse_id = last.warehouse_id
                  AND d.product_id = last.product_id AND d.day <= @To
                ORDER BY d.day DESC LIMIT 1) AS closing
         WHERE last.tenant_id = @Tenant AND last.company_id = @Company AND last.valid_to = 'infinity'
           AND (@Places::uuid[] IS NULL OR last.warehouse_id = ANY(@Places::uuid[])) AND (closing.quantity <> 0 OR closing.value <> 0)
         GROUP BY 1
        """,
        Parameters(filter));

    /// <summary>Entradas y salidas del periodo, por tipo o por producto.</summary>
    /// <param name="kind">Solo ese tipo, por producto; <c>null</c> = una fila por tipo.</param>
    public Task<SummaryPage<MovementRow, MovementTotals>> MovementsAsync(
        string? kind, SummaryFilter filter, PageRequest page, CancellationToken cancellationToken) =>
        PageAsync<MovementRow, MovementTotals>(
            SummaryKind.Stock, MovementsQuery(kind, filter), """
            count(*) AS Rows, coalesce(sum(movements), 0)::bigint AS Movements, coalesce(sum(valuein), 0) AS ValueIn,
                   coalesce(sum(valueout), 0) AS ValueOut
            """,
            filter.CompanyId, page, cancellationToken);

    public IAsyncEnumerable<MovementRow> StreamMovementsAsync(string? kind, SummaryFilter filter, CancellationToken cancellationToken) =>
        StreamAsync(MovementsQuery(kind, filter), cancellationToken);

    private Source<MovementRow> MovementsQuery(string? kind, SummaryFilter filter) => new(
        kind is null ? ByKind : ByMoved,
        (kind is null ? "kind, '00000000-0000-0000-0000-000000000000'::uuid AS id" : "''::text AS kind, id") +
        ", movements, quantityin, quantityout, valuein, valueout, moved",
        $"""
        SELECT {(kind is null ? "kind::text AS kind" : "product_id AS id")}, sum(movements)::bigint AS movements, sum(quantity_in) AS quantityin,
               sum(quantity_out) AS quantityout, sum(value_in) AS valuein, sum(value_out) AS valueout, sum(value_in + value_out) AS moved
          FROM reports.stock_movement_daily
         WHERE {Where("warehouse_id")} AND (@Kind::text IS NULL OR kind = @Kind::text)
         GROUP BY 1
        """,
        Parameters(filter, kind: kind));

    public Task<SummaryPage<TurnoverRow, TurnoverTotals>> TurnoverAsync(
        bool slowestFirst, SummaryFilter filter, PageRequest page, CancellationToken cancellationToken) =>
        PageAsync<TurnoverRow, TurnoverTotals>(
            SummaryKind.Stock, TurnoverQuery(slowestFirst, filter), """
            count(*) AS Rows, coalesce(sum(cost), 0) AS Cost, coalesce(sum(averagevalue), 0) AS AverageValue,
                   CASE WHEN coalesce(sum(averagevalue), 0) > 0 THEN round(sum(cost) / sum(averagevalue), 4) ELSE 0 END AS Turnover
            """,
            filter.CompanyId, page, cancellationToken);

    public IAsyncEnumerable<TurnoverRow> StreamTurnoverAsync(bool slowestFirst, SummaryFilter filter, CancellationToken cancellationToken) =>
        StreamAsync(TurnoverQuery(slowestFirst, filter), cancellationToken);

    /// <summary>
    /// Lo acumulado hasta el final del periodo menos lo acumulado antes de empezar: dos lecturas por producto y almacén, sin recorrer los días.
    /// El promedio es exacto, porque cada cierre pesa los días en que estuvo vigente.
    /// </summary>
    private Source<TurnoverRow> TurnoverQuery(bool slowestFirst, SummaryFilter filter) => new(
        slowestFirst ? Slowest : Fastest,
        "id, sold, cost, averagequantity, averagevalue, turnover",
        $"""
        SELECT id, sold, cost, averagequantity, averagevalue,
               CASE WHEN averagevalue > 0 THEN round(cost / averagevalue, 4) ELSE 0 END AS turnover
          FROM (SELECT last.product_id AS id, sum(closing.sold_quantity - coalesce(opening.sold_quantity, 0)) AS sold,
                       sum(closing.sold_cost - coalesce(opening.sold_cost, 0)) AS cost,
                       round(sum(closing.quantity_days - coalesce(opening.quantity_days, 0)) / (@To - @From + 1), 6) AS averagequantity,
                       round(sum(closing.value_days - coalesce(opening.value_days, 0)) / (@To - @From + 1), 4) AS averagevalue
                  FROM reports.stock_daily AS last
                 CROSS JOIN LATERAL ({Until("<= @To", "@To + 1")}) AS closing
                  LEFT JOIN LATERAL ({Until("< @From", "@From")}) AS opening ON TRUE
                 WHERE last.tenant_id = @Tenant AND last.company_id = @Company AND last.valid_to = 'infinity'
                   AND (@Places::uuid[] IS NULL OR last.warehouse_id = ANY(@Places::uuid[]))
                 GROUP BY last.product_id) AS product
         WHERE averagevalue <> 0 OR cost <> 0
        """,
        Parameters(filter));

    /// <summary>Acumulados de un producto y almacén en su último cierre que cumple la condición, llevados hasta el principio de otro día.</summary>
    private static string Until(string last, string day) =>
        $"""
        SELECT d.quantity_days + d.quantity * ({day} - d.day) AS quantity_days, d.value_days + d.value * ({day} - d.day) AS value_days,
               d.sold_quantity, d.sold_cost
          FROM reports.stock_daily AS d
         WHERE d.tenant_id = last.tenant_id AND d.company_id = last.company_id AND d.warehouse_id = last.warehouse_id
           AND d.product_id = last.product_id AND d.day {last}
         ORDER BY d.day DESC LIMIT 1
        """;

    // ---------- Común ----------

    private static string Where(string place) =>
        $"""
        tenant_id = @Tenant AND company_id = @Company AND day BETWEEN @From AND @To
          AND (@Places::uuid[] IS NULL OR {place} = ANY(@Places::uuid[]))
        """;

    private object Parameters(SummaryFilter filter, Guid? salesperson = null, Guid? customer = null, string? kind = null) => new
    {
        Tenant = tenant.TenantId!.Value, Company = filter.CompanyId, Places = filter.Places?.ToArray(), filter.From, filter.To,
        Salesperson = salesperson, Customer = customer, Kind = kind,
    };

    private async Task<SummaryPage<TRow, TTotals>> PageAsync<TRow, TTotals>(
        SummaryKind kind, Source<TRow> source, string totals, Guid companyId, PageRequest page, CancellationToken cancellationToken)
        where TRow : class
        where TTotals : class
    {
        await using var connection = await reports.OpenAsync(cancellationToken);
        TTotals? total = null;
        ReportPage<TRow> found;
        if (page.Cursor is null)
        {
            (found, total) = await connection.FirstPageAsync<TRow, TTotals>(
                source.Order, source.Sql, source.Columns, totals, source.Parameters, page, cancellationToken);
        }
        else
        {
            found = await connection.PageAsync(source.ToQuery(), page, cancellationToken);
        }

        return new SummaryPage<TRow, TTotals>(
            found.Items, found.NextCursor, total, await FreshnessAsync(connection, kind, companyId, cancellationToken));
    }

    private async IAsyncEnumerable<TRow> StreamAsync<TRow>(Source<TRow> source, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken, export: true);
        await foreach (var row in connection.StreamAsync(source.ToQuery(), cancellationToken))
        {
            yield return row;
        }
    }

    /// <summary>Lo más atrasado entre la réplica, el día pendiente más antiguo y la última señal del worker.</summary>
    private async Task<Freshness> FreshnessAsync(
        ReportConnection connection, SummaryKind kind, Guid companyId, CancellationToken cancellationToken)
    {
        var state = (await connection.ReadAsync(
            """
            SELECT s.completed_at IS NOT NULL, s.refreshed_at,
                   (SELECT min(p.requested_at) FROM reports.pending_day AS p
                     WHERE p.tenant_id = @Tenant AND p.kind = @Kind AND p.company_id = @Company)
              FROM reports.summary_state AS s WHERE s.tenant_id = @Tenant
            """,
            new { Tenant = tenant.TenantId!.Value, Kind = (short)kind, Company = companyId },
            r => (Complete: r.GetBoolean(0), RefreshedAt: r.GetFieldValue<DateTimeOffset>(1),
                PendingSince: r.IsDBNull(2) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(2)),
            cancellationToken)).SingleOrDefault();
        if (!state.Complete)
        {
            return new Freshness(connection.DataAsOf, Building: true);
        }

        var now = clock.GetUtcNow();
        DateTimeOffset?[] delays =
        [
            connection.DataAsOf,
            state.PendingSince is { } pending && now - pending > PendingTolerance ? pending : null,
            now - state.RefreshedAt > HeartbeatTolerance ? state.RefreshedAt : null,
        ];
        return new Freshness(delays.Min(), Building: false);
    }

    /// <param name="Columns">Las de <typeparamref name="TRow"/> a partir de las de <paramref name="Sql"/>.</param>
    private sealed record Source<TRow>(Keyset<TRow> Order, string Columns, string Sql, object Parameters)
    {
        /// <summary>El cursor filtra sobre lo ya agrupado: por eso la consulta va dentro de otra.</summary>
        public ReportQuery<TRow> ToQuery() => new(
            Order, k => $"SELECT {Columns} FROM ({Sql}) AS r WHERE {k.Where} ORDER BY {k.OrderBy} LIMIT {k.Limit}", Parameters);
    }
}
