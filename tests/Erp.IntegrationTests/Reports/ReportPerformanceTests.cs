using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Dapper;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Reports.Endpoints;
using Erp.Seeder;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Reports;

/// <summary>
/// Cada reporte responde a tiempo sobre los datos de <c>tools/Erp.Seeder</c>, y lo que dice cuadra con los documentos. La medición oficial
/// es con dos millones de líneas: <c>ERP_SEED_LINES=2000000</c>. Sin la variable se siembran pocas, para que la suite no se alargue.
/// </summary>
public sealed class ReportPerformanceTests(PostgresFixture fixture, ITestOutputHelper output)
{
    private const int DefaultLines = 40_000;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);
    private static readonly string[] Groupings = ["day", "month", "salesperson", "customer", "product"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_report_answers_in_time_and_matches_the_documents()
    {
        var lines = int.Parse(Environment.GetEnvironmentVariable("ERP_SEED_LINES") ?? $"{DefaultLines}", CultureInfo.InvariantCulture);
        var admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        var plan = lines < 1_000_000 ? new SeedPlan { Lines = lines, Products = 500, Customers = 200, Days = 120 } : new SeedPlan { Lines = lines };
        var watch = Stopwatch.StartNew();
        var seed = await new SyntheticDataSeeder(fixture.AppServices.GetRequiredService<TenantScopeFactory>())
            .SeedAsync(admin.TenantId, plan, fixture.OwnerConnectionString, step => output.WriteLine($"{watch.Elapsed:mm\\:ss} {step}"), Ct);
        output.WriteLine($"{watch.Elapsed:mm\\:ss} {seed}");
        ((double)seed.Lines).ShouldBe(lines, lines * 0.05);

        await using var api = new IdentityApiFactory(fixture);
        using var client = api.ClientFor(admin);
        await AccessTestData.SynchronizeAsync(api.Services);
        await using var connection = await fixture.OpenAppConnectionAsync(admin.TenantId);
        await ShouldMatchAsync(connection, client, seed.CompanyId);

        var slow = new List<string>();
        foreach (var route in await RoutesAsync(connection, seed.CompanyId, plan.Days))
        {
            var times = new List<double>();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var started = Stopwatch.GetTimestamp();
                using var response = await client.GetAsync(route, Ct);
                var body = await response.Content.ReadAsStringAsync(Ct);
                times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                response.StatusCode.ShouldBe(HttpStatusCode.OK, $"{route}: {body}");
            }

            output.WriteLine($"{string.Join(" / ", times.Select(t => $"{t,6:F0}"))} ms  {route.Replace($"companyId={seed.CompanyId}", string.Empty, StringComparison.Ordinal)}");
            if (times.Max() >= Limit.TotalMilliseconds)
            {
                slow.Add($"{route}: {times.Max():F0} ms");
            }
        }

        slow.ShouldBeEmpty();
    }

    /// <summary>Todo el histórico, que es el peor caso, y además lo que se abre por defecto.</summary>
    private static async Task<IReadOnlyList<string>> RoutesAsync(Npgsql.NpgsqlConnection connection, Guid company, int days)
    {
        var (product, warehouse) = await connection.QuerySingleAsync<(Guid, Guid)>(
            "SELECT product_id, warehouse_id FROM reports.stock_movement_daily GROUP BY 1, 2 ORDER BY sum(movements) DESC LIMIT 1");
        var customer = await connection.ExecuteScalarAsync<Guid>(
            "SELECT customer_id FROM reports.sales_party_daily GROUP BY 1 ORDER BY sum(documents) DESC LIMIT 1");
        var (from, to) = await connection.QuerySingleAsync<(string, string)>(
            "SELECT (max(day) - @days + 1)::text, max(day)::text FROM reports.stock_movement_daily", new { days });
        var all = $"companyId={company}&from={from}&to={to}";
        const string R = ReportsEndpoints.RoutePrefix;
        return
        [
            $"{R}/dashboard?companyId={company}",
            $"{R}/sales?companyId={company}",
            .. Groupings.Select(g => $"{R}/sales?{all}&groupBy={g}"),
            $"{R}/sales?{all}&groupBy=day&customerId={customer}",
            $"{R}/commissions?{all}",
            $"{R}/commission-movements?{all}",
            $"{R}/receivables-aging?companyId={company}",
            $"{R}/payables-aging?companyId={company}",
            $"{R}/stock-valuation?companyId={company}",
            $"{R}/stock-valuation?companyId={company}&groupBy=warehouse",
            $"{R}/stock-valuation?companyId={company}&asOf={from}",
            $"{R}/stock-movements?{all}",
            $"{R}/stock-movements?{all}&kind=sale",
            $"{R}/turnover?{all}",
            $"{R}/turnover?{all}&order=slowest",
            $"{R}/replenishment?companyId={company}&status=below_min",
            $"{R}/replenishment?companyId={company}&status=all",
            $"{R}/fiscal-documents?{all}",
            $"/api/v1/inventory/kardex?productId={product}&warehouseId={warehouse}&from={from}&to={to}",
        ];
    }

    private static async Task ShouldMatchAsync(Npgsql.NpgsqlConnection connection, HttpClient client, Guid company)
    {
        var stored = await connection.QuerySingleAsync<(decimal Sold, decimal Debt, decimal Owed, decimal Worth, decimal Lowest)>(
            """
            SELECT (SELECT sum(CASE WHEN document_type = 'sales.credit_note' THEN -base_total ELSE base_total END)
                      FROM sales.document WHERE company_id = @company AND issued_at IS NOT NULL AND voided_at IS NULL),
                   (SELECT sum(amount - applied) FROM receivables.open_item WHERE company_id = @company AND side = 1 AND nature = 1),
                   (SELECT sum(amount - applied) FROM receivables.open_item WHERE company_id = @company AND side = 2),
                   (SELECT sum(value) FROM inventory.product_cost WHERE company_id = @company),
                   (SELECT min(quantity) FROM reports.stock_daily WHERE company_id = @company)
            """,
            new { company }, commandTimeout: 120);
        var dashboard = await ReadAsync<DashboardResponse>(client, $"{ReportsEndpoints.RoutePrefix}/dashboard?companyId={company}");
        var sales = await ReadAsync<ReportResponse<SalesReportRow, SalesReportTotals>>(
            client, $"{ReportsEndpoints.RoutePrefix}/sales?companyId={company}&from={dashboard.Today.AddDays(-1000):yyyy-MM-dd}&to={dashboard.Today:yyyy-MM-dd}&groupBy=product");

        sales.Building.ShouldBeFalse();
        sales.Totals!.Total.ShouldBe(stored.Sold);
        dashboard.Receivable!.Pending.ShouldBe(stored.Debt);
        dashboard.Payable!.Pending.ShouldBe(stored.Owed);
        dashboard.Stock!.Value.ShouldBe(stored.Worth);
        stored.Lowest.ShouldBeGreaterThanOrEqualTo(0, "Las compras sintéticas cubren lo vendido.");
    }

    private static async Task<T> ReadAsync<T>(HttpClient client, string route)
    {
        using var response = await client.GetAsync(route, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }
}
