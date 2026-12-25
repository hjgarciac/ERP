using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Erp.BuildingBlocks.Identity;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Support;
using Erp.Modules.Currencies.Application;
using Erp.Modules.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Localization;

/// <summary>De la fuente oficial a la factura: la tasa del día se guarda sola y es la que se usa al emitir en dólares.</summary>
public sealed class ColombianRateTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Provider = "co_trm";

    private readonly FakeSource _source = new();
    private IdentityApiFactory _api = null!;
    private IdentityApiFactory _worker = null!;
    private HttpClient _client = null!;
    private InventoryScenario _stock = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        // Como en el worker: sin petición, lo hace el usuario del sistema.
        _worker = new IdentityApiFactory(fixture, configure: services =>
        {
            services.AddHttpClient(Provider).ConfigurePrimaryHttpMessageHandler(() => _source);
            services.Replace(ServiceDescriptor.Scoped<ICurrentUser>(s => s.GetRequiredService<ActingUser>()));
        });
        var admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(admin);
        _stock = await InventoryScenario.CreateAsync(fixture, admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        await _stock.NumberAsync([SalesDocumentTypes.Invoice]);
        foreach (var currency in new[] { "COP", "USD" })
        {
            await SendAsync("PUT", $"/api/v1/currencies/{currency}", new { rounding = "half_up", isActive = true });
        }

        await SendAsync("PUT", "/api/v1/currencies/rate-types/official", new { providerCode = Provider });
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _worker.DisposeAsync();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task The_daily_rate_is_saved_and_used_to_issue_in_dollars()
    {
        _source.Rate = "4123.45";
        await _worker.Services.GetRequiredService<RateFeed>().RunAsync(Ct);

        _source.Requested.ShouldNotBeNull().Scheme.ShouldBe(Uri.UriSchemeHttps);
        (await IssueInDollarsAsync()).ShouldBe((4123.45m, "automatic"), "El documento guarda la tasa y cuál fue.");
    }

    [Fact]
    public async Task When_the_source_is_down_a_manual_rate_is_used_and_the_source_never_replaces_it()
    {
        _source.Fails = true;
        await _worker.Services.GetRequiredService<RateFeed>().RunAsync(Ct);
        (await _stock.ScalarAsync<long>("SELECT count(*) FROM currencies.exchange_rate")).ShouldBe(0);

        await SendAsync("POST", "/api/v1/currencies/rates", new
        {
            from = "USD", to = "COP", rateType = "official", valueDate = _stock.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            valueTime = "00:00:00", rate = "4000",
        });
        (_source.Fails, _source.Rate) = (false, "4123.45");
        await _worker.Services.GetRequiredService<RateFeed>().RunAsync(Ct);

        (await IssueInDollarsAsync()).ShouldBe((4000m, "manual"));
    }

    private async Task<(decimal Rate, string Source)> IssueInDollarsAsync()
    {
        var product = await _stock.CreateProductAsync("TRM");
        var list = (await SendAsync("POST", "/api/v1/catalog/price-lists", new { name = "Dólares", currency = "USD", pricesIncludeTax = false, isDefault = true, isActive = true }))
            .GetProperty("id").GetGuid();
        await SendAsync("POST", "/api/v1/catalog/prices", new { priceListId = list, productId = product.Id, unit = "unit", price = "10", validFrom = "2026-01-01" });
        (await _stock.MoveAsync(InventoryScenario.Receive(InventoryScenario.Line(product, _stock.A, 5)))).IsSuccess.ShouldBeTrue();
        var customer = (await SendAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "900100", legalName = "Cliente", isActive = true }))
            .GetProperty("id").GetGuid();
        await SendAsync("PUT", $"/api/v1/parties/{customer}/roles/customer", new { isActive = true, paymentTermDays = 30 });

        var header = (await SendAsync("POST", "/api/v1/sales/invoices", new
        {
            branchId = _stock.Structure.BranchA, partyId = customer, warehouseId = _stock.A.WarehouseId, currency = "USD",
            payment = new { kind = "cash" }, lines = new[] { new { productId = product.Id, quantity = "2" } }, issue = true,
        })).GetProperty("header");
        (header.GetProperty("status").GetString(), header.GetProperty("currency").GetString()).ShouldBe(("issued", "USD"));
        var id = header.GetProperty("id").GetGuid();
        return (
            await _stock.ScalarAsync<decimal>("SELECT exchange_rate FROM sales.document WHERE id = @id", new { id }),
            await _stock.ScalarAsync<string>(
                "SELECT r.source FROM sales.document AS d JOIN currencies.exchange_rate AS r ON r.id = d.exchange_rate_id WHERE d.id = @id", new { id }));
    }

    private async Task<JsonElement> SendAsync(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue($"{method} {route}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>Contesta como el servicio de datos abiertos: una sola tasa para muchos días.</summary>
    private sealed class FakeSource : HttpMessageHandler
    {
        public string Rate { get; set; } = "1";

        public bool Fails { get; set; }

        public Uri? Requested { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested = request.RequestUri;
            return Task.FromResult(Answer());
        }

        /// <summary>La libera quien hizo la petición.</summary>
        private HttpResponseMessage Answer() => Fails
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    $$"""[{"valor":"{{Rate}}","unidad":"COP","vigenciadesde":"2020-01-01T00:00:00.000","vigenciahasta":"2099-12-31T00:00:00.000"}]""",
                    Encoding.UTF8, "application/json"),
            };
    }
}
