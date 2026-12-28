using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.DataTransfer;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Endpoints;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Reports.Endpoints;
using Erp.Modules.Reports.Infrastructure;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Reports;

/// <summary>
/// Reportes con Erp.Api y todos los módulos reales sobre PostgreSQL: lo que se vende, se mueve y se debe sale en los reportes y el
/// tablero, solo para quien puede verlo y solo de su tenant.
/// </summary>
public abstract class ReportsTestBase(PostgresFixture fixture) : IAsyncLifetime
{
    private protected const string Route = ReportsEndpoints.RoutePrefix;
    private protected static readonly string[] ReportRoutes =
    [
        "dashboard", "sales", "commissions", "commission-movements", "receivables-aging", "payables-aging", "stock-valuation", "stock-movements", "turnover", "replenishment", "fiscal-documents",
    ];

    private protected const string Levels = "/api/v1/inventory/stock-levels";

    private protected PostgresFixture Fixture => fixture;

    private protected IdentityApiFactory _api = null!;
    private protected TestUser _admin = null!;
    private protected HttpClient _client = null!;
    private protected InventoryScenario _stock = null!;
    private protected Guid _customer;
    private protected Guid _priceList;

    private protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    private protected Guid Company => _stock.Structure.Company;

    private protected DateOnly Today => _stock.Today;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _stock = await CreateAsync(fixture, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        foreach (var branch in new[] { _stock.Structure.BranchA, _stock.Structure.BranchB })
        {
            foreach (var type in new[]
                     {
                         SalesDocumentTypes.Invoice, SalesDocumentTypes.CreditNote, SalesDocumentTypes.Return, PurchasingDocumentTypes.Order,
                         PurchasingDocumentTypes.Receipt,
                     })
            {
                var code = type[^3..].ToUpperInvariant() + (branch == _stock.Structure.BranchA ? "A" : "B") + type.Length.ToString(CultureInfo.InvariantCulture);
                await _stock.NumberAsync(type, code, Company, branch);
            }
        }

        await SendOkAsync("PUT", "/api/v1/currencies/COP", new { rounding = "half_up", isActive = true });
        _priceList = await IdOfAsync("POST", "/api/v1/catalog/price-lists", new { name = "General", currency = "COP", pricesIncludeTax = false, isDefault = true, isActive = true });
        _customer = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "900700", legalName = "Cliente 900700", isActive = true });
        await SendOkAsync("PUT", $"/api/v1/parties/{_customer}/roles/customer", new { isActive = true, paymentTermDays = 30 });
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        _client.Dispose();
        await _api.DisposeAsync();
    }

    private protected async Task<string> ExportAsync(string list, string? option)
    {
        var parameters = new Dictionary<string, string> { ["companyId"] = Company.ToString() };
        if (option?.Split('=') is [var name, var value])
        {
            parameters[name] = value;
        }

        var job = await OkAsync<ExportJobResponse>("POST", DataTransferEndpoints.ExportsRoute, new { list, format = "csv", parameters });
        while (await _stock.InScopeAsync((services, ct) => DataTransferJobs.RunNextAsync(services, new DataTransferOptions(), NullLogger.Instance, ct)))
        {
            // Corre el worker hasta que no quede trabajo pendiente.
        }

        var done = await GetAsync<ExportJobResponse>($"{DataTransferEndpoints.ExportsRoute}/{job.Id}");
        done.Status.ShouldBe(ExportStatus.Completed, list);
        var file = await _client.GetStringAsync($"{DataTransferEndpoints.ExportsRoute}/{job.Id}/file", Ct);
        file.ShouldNotContain("exports.reports", Case.Sensitive, "Los títulos de las columnas están traducidos.");
        return file;
    }

    private protected IEnumerable<string> AllReports() => ReportRoutes.Select(r => $"{Route}/{r}?companyId={Company}");

    /// <summary>Lo que hace el worker en cada pasada.</summary>
    private protected async Task<int> RefreshAsync()
    {
        await _stock.InScopeAsync(EnqueueAsync);
        (await IsPendingAsync()).ShouldBeTrue();
        var done = await _stock.InScopeAsync((scope, ct) => scope.GetRequiredService<ISummaryRefresher>().RunAsync(TimeSpan.FromMinutes(1), ct));
        (await IsPendingAsync()).ShouldBeFalse("Al día, el worker no vuelve hasta que cambie algo o toque anotar que sigue vivo.");
        return done;

        Task<bool> IsPendingAsync() => PendingWork.IsPendingAsync<SummaryPolling>(fixture.AppServices, _stock.TenantId, SummaryRefresher.PendingSql);
    }

    private static async Task<int> EnqueueAsync(IServiceProvider scope, CancellationToken ct)
    {
        // Sin cola en las pruebas de API: los días que cambiaron se anotan como lo harían los handlers.
        var queue = scope.GetRequiredService<IPendingDays>();
        await queue.AddAsync(await scope.GetRequiredService<IStockSummarySource>().ListDaysAsync(ct), ct);
        foreach (var day in await scope.GetRequiredService<ISalesSummarySource>().ListDaysAsync(ct))
        {
            await queue.AddAsync(day, ct);
        }

        return 0;
    }

    private protected DateOnly DayOf(int day) => Today.AddDays(day - 10);

    private protected async Task MoveAsync(int day, params StockRequest[] requests)
    {
        foreach (var request in requests)
        {
            var dated = request.Operation == StockOperation.Receive
                ? StockRequest.Receipt(request.Kind!.Value, request.Source, request.Lines, DayOf(day))
                : StockRequest.Issue(request.Kind!.Value, request.Source, request.Lines, DayOf(day));
            (await _stock.MoveAsync(dated)).IsSuccess.ShouldBeTrue();
        }
    }

    /// <summary>Cierres o acumulados que no son la suma de lo anterior, o que no encadenan con el día siguiente.</summary>
    private protected Task<IReadOnlyList<string>> FindChainErrorsAsync() => _stock.QueryAsync<string>(
        """
        SELECT product_id || ' ' || day FROM (
            SELECT product_id, day, quantity, value, valid_to, quantity_days, value_days, sold_quantity, sold_cost,
                   coalesce(lag(quantity_days) OVER w + lag(quantity) OVER w * (day - lag(day) OVER w), 0) AS all_quantity_days,
                   coalesce(lag(value_days) OVER w + lag(value) OVER w * (day - lag(day) OVER w), 0) AS all_value_days,
                   (SELECT coalesce(sum(m.quantity_out - m.quantity_in), 0) FROM reports.stock_movement_daily AS m
                     WHERE m.warehouse_id = s.warehouse_id AND m.product_id = s.product_id AND m.day <= s.day
                       AND m.kind IN ('sale', 'sale_return')) AS all_sold,
                   (SELECT coalesce(sum(m.value_out - m.value_in), 0) FROM reports.stock_movement_daily AS m
                     WHERE m.warehouse_id = s.warehouse_id AND m.product_id = s.product_id AND m.day <= s.day
                       AND m.kind IN ('sale', 'sale_return')) AS all_cost,
                   sum(net_quantity) OVER w AS total, sum(net_value) OVER w AS worth, lead(day, 1, 'infinity') OVER w AS next
              FROM reports.stock_daily AS s WINDOW w AS (PARTITION BY warehouse_id, product_id ORDER BY day)) AS c
         WHERE quantity <> total OR value <> worth OR valid_to <> next OR quantity_days <> all_quantity_days OR value_days <> all_value_days
            OR sold_quantity <> all_sold OR sold_cost <> all_cost
        """);

    private protected async Task<string> SnapshotAsync() => string.Join('\n', await _stock.QueryAsync<string>(
        """
        SELECT concat_ws(' ', 'P', day, branch_id, product_id, quantity, discount, net, tax, total) FROM reports.sales_product_daily
        UNION ALL SELECT concat_ws(' ', 'T', day, branch_id, salesperson_id, customer_id, documents, net, tax, total) FROM reports.sales_party_daily
        UNION ALL SELECT concat_ws(' ', 'M', day, warehouse_id, product_id, kind, movements, quantity_in, quantity_out, value_in, value_out) FROM reports.stock_movement_daily
        UNION ALL SELECT concat_ws(' ', 'S', day, warehouse_id, product_id, valid_to, net_quantity, net_value, quantity, value,
                                   quantity_days, value_days, sold_quantity, sold_cost) FROM reports.stock_daily
        ORDER BY 1
        """));

    private protected Task<ReportResponse<SalesReportRow, SalesReportTotals>> SalesAsync(string groupBy, string? more = null, HttpClient? client = null) =>
        GetAsync<ReportResponse<SalesReportRow, SalesReportTotals>>($"{Route}/sales?companyId={Company}&groupBy={groupBy}{more}", client);

    private protected Task<ReportResponse<StockValuationRow, StockValuationTotals>> ValuationAsync(string more) =>
        GetAsync<ReportResponse<StockValuationRow, StockValuationTotals>>($"{Route}/stock-valuation?companyId={Company}{more}");

    private protected Task<ReplenishmentReportResponse> ReplenishmentAsync(string more) =>
        GetAsync<ReplenishmentReportResponse>($"{Route}/replenishment?companyId={Company}{more}");

    private protected Task<DashboardResponse> DashboardAsync(HttpClient client, string? more = null) =>
        GetAsync<DashboardResponse>($"{Route}/dashboard?companyId={Company}{more}", client);

    private protected object LevelBody(Product product, string min, string? max, uint? rowVersion) =>
        new { productId = product.Id, warehouseId = _stock.A.WarehouseId, minQuantity = min, maxQuantity = max, rowVersion };

    private protected Task<StockLevelResponse> LevelAsync(Product product, string min, string? max) =>
        OkAsync<StockLevelResponse>("PUT", Levels, LevelBody(product, min, max, null));

    private protected async Task<Product> ProductAsync(string sku, string price, decimal stock)
    {
        var product = await _stock.CreateProductAsync(sku);
        await IdOfAsync("POST", "/api/v1/catalog/prices", new { priceListId = _priceList, productId = product.Id, unit = "unit", price, validFrom = "2026-01-01" });
        (await _stock.MoveAsync(Receive(Line(product, _stock.A, stock)))).IsSuccess.ShouldBeTrue();
        return product;
    }

    private protected Task<SalesDocumentResponse> InvoiceAsync(Guid branch, params (Product Product, string Quantity)[] lines) =>
        OkAsync<SalesDocumentResponse>("POST", $"{SalesEndpoints.RoutePrefix}/invoices", new
        {
            branchId = branch,
            partyId = _customer,
            warehouseId = branch == _stock.Structure.BranchA ? _stock.A.WarehouseId : _stock.B.WarehouseId,
            payment = new { kind = "cash" },
            lines = lines.Select(l => new { productId = l.Product.Id, quantity = l.Quantity, discountPercent = "0" }).ToArray(),
            issue = true,
        });

    private protected async Task ChargeAsync(LedgerSide side, Guid party, decimal amount, int dueInDays)
    {
        var date = Today.AddDays(-100);
        var source = Guid.CreateVersion7();
        var registered = await _stock.InTransactionAsync(async (_, transaction, ct) => await _stock.InScopeAsync((scope, _) =>
            scope.GetRequiredService<IReceivablesLedger>().RegisterAsync(
                new LedgerEntry(
                    source, side == LedgerSide.Receivable ? "sales.invoice" : "purchasing.invoice", "T-" + source.ToString()[^8..], side,
                    LedgerNature.Charge, Company, _stock.Structure.BranchA, party, date, "COP", amount, "COP", amount,
                    [new LedgerInstallment(1, Today.AddDays(dueInDays), amount)]),
                transaction, ct)) is { IsFailure: true } failed
            ? SharedKernel.Results.Result.Failure<int>(failed.Error)
            : SharedKernel.Results.Result.Success(0));
        registered.IsSuccess.ShouldBeTrue(registered.IsFailure ? registered.Error.Code : null);
    }

    /// <summary>Dos aceptados y uno rechazado hoy, y uno aceptado un minuto antes de que empezara el día en Bogotá.</summary>
    private protected async Task SeedSubmissionsAsync()
    {
        var midnight = new DateTimeOffset(Today.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(-5)).ToUniversalTime();
        await using var connection = await fixture.OpenOwnerConnectionAsync();
        await SqlMapper.ExecuteAsync(connection,
            """
            INSERT INTO localization.fiscal_submission
                   (tenant_id, id, company_id, branch_id, store, document_id, document_type, issued_at, round, status, may_have_arrived, attempts, waits,
                    in_contingency, created_at, created_by)
            SELECT @TenantId, gen_random_uuid(), @Company, @Branch, 'sales', gen_random_uuid(), 'sales.invoice', @midnight + s.minute * interval '1 minute', 1,
                   s.status, false, 1, 0, false, now(), @TenantId
              FROM (VALUES ('accepted', 0), ('accepted', 1), ('rejected', 2), ('accepted', -1)) AS s (status, minute)
            """,
            new { _stock.TenantId, Company, Branch = _stock.Structure.BranchA, midnight });
    }

    private protected static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private protected async Task SendOkAsync(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
    }

    private protected async Task<Guid> IdOfAsync(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(text);
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
    }

    private protected async Task<T> GetAsync<T>(string route, HttpClient? client = null)
    {
        using var response = await (client ?? _client).GetAsync(route, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private protected async Task<T> OkAsync<T>(string method, string route, object? body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private protected Task<string> CodeAsync(string route, HttpStatusCode status, HttpClient? client = null) => SendCodeAsync("GET", route, status, null, client);

    private protected async Task<string> SendCodeAsync(string method, string route, HttpStatusCode status, object? body, HttpClient? client = null)
    {
        using var response = await AccessTestData.SendAsync(client ?? _client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("code").GetString()!;
    }
}
