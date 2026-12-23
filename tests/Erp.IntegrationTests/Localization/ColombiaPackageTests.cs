using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Support;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Rules.Endpoints;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Localization;

/// <summary>El paquete de Colombia como lo usa una empresa: se activa por la Api y sus reglas se simulan antes de confiar en ellas.</summary>
public sealed class ColombiaPackageTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Version = "0.2.0";

    private static readonly object Fiscal = new Dictionary<string, object>
    {
        ["co.vat_regime"] = "responsible",
        ["co.income_regime"] = "filer",
        // Con fechas: deja de ser agente de retención a mitad de año.
        ["co.withholding_agent"] = new object[]
        {
            new { value = "yes", from = "2026-01-01", to = "2026-06-30" }, new { value = "no", from = "2026-07-01" },
        },
        // Varias a la vez y sin fechas.
        ["co.responsibilities"] = new object[] { new { value = "example_a" }, new { value = "example_b" } },
    };

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private InventoryScenario _tenant = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _tenant = await InventoryScenario.CreateAsync(fixture, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        await SendAsync("PUT", "/api/v1/currencies/COP", new { rounding = "half_up", isActive = true });
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task It_is_not_activated_without_the_fiscal_data_its_rules_need()
    {
        using var response = await AccessTestData.SendAsync(_client, "PUT", CompanyRoute, await CompanyAsync(new { }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe("organization.company.fiscal_attribute_invalid");
        problem.GetProperty("args").GetProperty("attribute").GetString().ShouldStartWith("co.");

        await SendAsync("PUT", CompanyRoute, await CompanyAsync(Fiscal));
    }

    [Fact]
    public async Task The_company_form_gets_what_the_package_asks_for_with_its_names()
    {
        var package = (await SendAsync("GET", "/api/v1/organization/options", null)).GetProperty("localizationPackages").EnumerateArray().Single();

        package.GetProperty("taxIdTypes").EnumerateArray().Select(t => t.GetProperty("code").GetString()).ShouldContain("co_nit");
        var attributes = package.GetProperty("companyAttributes").EnumerateArray().ToList();
        attributes.Where(a => a.GetProperty("required").GetBoolean()).Select(a => a.GetProperty("code").GetString())
            .ShouldBe(["co.vat_regime", "co.income_regime", "co.withholding_agent"], ignoreOrder: true);
        attributes.Where(a => a.GetProperty("multiple").GetBoolean()).Select(a => a.GetProperty("code").GetString()).ShouldBe(["co.responsibilities"]);
        var regime = attributes.Single(a => a.GetProperty("code").GetString() == "co.vat_regime");
        regime.GetProperty("name").GetString().ShouldBe("Régimen de IVA");
        regime.GetProperty("options")[0].GetProperty("name").GetString().ShouldBe("Responsable de IVA");
    }

    [Fact]
    public async Task The_simulator_shows_how_the_same_purchase_changes_between_two_withholding_periods()
    {
        await SendAsync("PUT", CompanyRoute, await CompanyAsync(Fiscal));
        (await fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _tenant.TenantId, (services, ct) => services.GetRequiredService<IPackageSeeder>().SeedAsync(ct), Ct))
            .Single().Status.ShouldBe(PackageSeedStatus.Applied);
        var draft = await SendAsync("POST", $"{RulesEndpoints.SetsRoute}/taxes.co/draft", new { });

        // Un millón en compras generales a un declarante: por debajo de la base mínima de la suspensión y por encima de la siguiente.
        var context = new Dictionary<string, object>
        {
            ["document.type"] = "purchasing.invoice",
            ["company.withholding_agent"] = "yes",
            ["party.income_regime"] = "filer",
            ["line.withholding_category"] = "co.goods",
            ["withholding.base_amount"] = "1000000",
        };
        var simulation = await SendAsync("POST", $"{RulesEndpoints.VersionsRoute}/{draft.GetProperty("id").GetGuid()}/simulation", new
        {
            cases = new[]
            {
                new { name = "Suspensión", date = "2026-06-30", context },
                new { name = "Vigente otra vez", date = "2026-07-01", context },
                new { name = "2027 sin UVT", date = "2027-01-01", context },
            },
        });

        var cases = simulation.GetProperty("cases").EnumerateArray().Select(c => c.GetProperty("draft")).ToList();
        Applied(cases[0]).ShouldBeEmpty();
        Applied(cases[1]).ShouldBe(["income_goods_filer_2026_c"]);
        Status(cases[0], "income_goods_filer_2026_b").ShouldBe("not_matched", "Rige, pero la compra no llega a su base.");
        Status(cases[0], "income_goods_filer_2026_c").ShouldBe("out_of_validity");
        cases[2].GetProperty("error").GetProperty("code").GetString()
            .ShouldBe("rules.value_unit.not_available", "Sin la UVT del año no se retiene con la del anterior.");
    }

    private string CompanyRoute => $"/api/v1/organization/companies/{_tenant.Structure.Company}";

    private static IReadOnlyList<string> Applied(JsonElement evaluation) =>
        [.. evaluation.GetProperty("rules").EnumerateArray().Where(r => r.GetProperty("status").GetString() == "applied").Select(r => r.GetProperty("code").GetString()!)];

    private static string Status(JsonElement evaluation, string rule) =>
        evaluation.GetProperty("rules").EnumerateArray().Single(r => r.GetProperty("code").GetString() == rule).GetProperty("status").GetString()!;

    private async Task<object> CompanyAsync(object ext)
    {
        var stored = (await SendAsync("GET", "/api/v1/organization/companies", null)).GetProperty("items").EnumerateArray()
            .Single(c => c.GetProperty("id").GetGuid() == _tenant.Structure.Company);
        return new
        {
            legalName = "Empresa de prueba", countryCode = "CO", baseCurrency = "COP", taxIdType = "co_nit", taxId = "900100200",
            localizationPackage = "co", localizationVersion = Version, ext, isActive = true, rowVersion = stored.GetProperty("rowVersion").GetUInt32(),
        };
    }

    private async Task<JsonElement> SendAsync(string method, string route, object? body)
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue($"{method} {route}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }
}
