using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Organization;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Parties;
using Erp.Localization.Abstractions.Rates;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.LocalizationConformance;

/// <summary>
/// Instalar el paquete de otro país no cambia nada para los tenants que no trabajan en él (ADR-0038). La plantilla <c>xx</c> hace
/// de segundo país.
/// </summary>
public sealed class CountryIsolationTests(ConformanceApi api)
{
    private const string Parties = "/api/v1/parties";
    private const string Products = "/api/v1/catalog/products";
    private const string OrganizationOptions = "/api/v1/organization/options";

    /// <summary>Lo que los formularios ofrecen para elegir y sale de los paquetes.</summary>
    private static readonly string[] Options = [Parties + "/options", "/api/v1/catalog/tax-categories", "/api/v1/currencies/rate-types"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_colombian_tenant_gets_the_same_options_as_when_its_package_was_the_only_one()
    {
        await using var alone = new IdentityApiFactory(api.Database, configure: services => KeepOnly(services, "co"));
        alone.Services.GetRequiredService<LocalizationRegistry>().Packages.ShouldHaveSingleItem().Manifest.Code.ShouldBe("co");
        api.Api.Services.GetRequiredService<LocalizationRegistry>().Packages.Count.ShouldBeGreaterThan(1);

        // Con el paquete activo, con una empresa del país que aún no lo activó.
        foreach (var activated in new[] { true, false })
        {
            var admin = await CreateAdministratorAsync();
            await OrganizationTestData.CreateStructureAsync(api.Database.AppServices, admin.TenantId);
            using var before = alone.ClientFor(admin);
            using var after = api.Api.ClientFor(admin);
            if (activated)
            {
                await ActivateAsync(after, "co");
            }

            foreach (var route in Options)
            {
                (await after.GetStringAsync(route, Ct)).ShouldBe(await before.GetStringAsync(route, Ct), route);
            }

            (await after.GetStringAsync(Options[0], Ct)).ShouldContain("co_nit");
            (await after.GetStringAsync(Options[1], Ct)).ShouldContain("co.general");
        }
    }

    [Fact]
    public async Task Each_tenant_only_sees_its_country_and_one_with_companies_in_both_sees_both()
    {
        using var client = await ClientWithCompanyAsync();
        await ActivateAsync(client, "xx");
        await ShouldOfferAsync(client, colombia: false, other: true);

        using var both = await ConformanceCompany.CreateAsync(api, "co");
        await ShouldOfferAsync(both.Client, colombia: true, other: false);
        await both.AddCompanyAsync("xx");
        await ShouldOfferAsync(both.Client, colombia: true, other: true);
    }

    [Fact]
    public async Task What_is_not_offered_is_not_accepted_either()
    {
        using var client = await ClientWithCompanyAsync();

        await RefusedAsync(client, "POST", Parties, Party("xx_company", "900800700"), "parties.identification.type_invalid");
        await RefusedAsync(client, "POST", Products, Product("A", "xx.standard", null), "catalog.product.tax_category_unknown");
        await RefusedAsync(client, "POST", Products, Product("A", null, "xx.goods"), "catalog.product.withholding_category_unknown");
        var party = await SendAsync(client, "POST", Parties, Party("co_nit", "900800700"));
        await RefusedAsync(
            client, "POST", $"{Parties}/{party.GetProperty("id").GetGuid()}/tax-attributes",
            new { key = "xx.tax_regime", value = "general", validFrom = "2026-01-01" }, "parties.tax_attribute.key_unknown");
    }

    [Fact]
    public async Task What_was_already_assigned_can_still_be_edited_when_its_country_is_no_longer_offered()
    {
        using var client = await ClientWithCompanyAsync();
        var party = await SendAsync(client, "POST", Parties, Party("co_nit", "900800700"));
        var product = await SendAsync(client, "POST", Products, Product("A", "co.general", "co.goods"));
        await ActivateAsync(client, "xx");

        await SendAsync(client, "PUT", $"{Parties}/{party.GetProperty("id").GetGuid()}", Party("co_nit", "900800701", VersionOf(party)));
        await SendAsync(client, "PUT", $"{Products}/{product.GetProperty("id").GetGuid()}", Product("B", "co.general", "co.goods", VersionOf(product)));

        await RefusedAsync(client, "POST", Parties, Party("co_nit", "900800702"), "parties.identification.type_invalid");
        await RefusedAsync(client, "POST", Products, Product("C", "co.general", null), "catalog.product.tax_category_unknown");
    }

    [Theory]
    [InlineData("co", "xx")]
    [InlineData("ve", "co")]
    public async Task Each_company_of_a_tenant_in_two_countries_calculates_with_its_own_rules(string first, string second)
    {
        // Un paquete en vista previa va primero: con él, el tenant se crea de prueba.
        using var one = await ConformanceCompany.CreateAsync(api, first);
        var other = await one.AddCompanyAsync(second);

        foreach (var company in new[] { one, other })
        {
            var cases = GoldenFiles.Cases.Values
                .Where(c => c.Package == company.Package.Manifest.Code && c is { Company: null, Party: null }).ToList();
            cases.ShouldNotBeEmpty();
            foreach (var golden in cases)
            {
                await company.RegisterRatesAsync(golden.Rates ?? []);
                await GoldenCaseTests.ShouldMatchAsync(company, golden);
            }
        }
    }

    [Fact]
    public async Task A_preview_package_is_only_seen_and_activated_by_test_tenants()
    {
        var package = AsPreview(AssemblyOf("xx"));
        var version = package.Manifest.Version.ToString();
        await using var preview = new IdentityApiFactory(api.Database, configure: services =>
        {
            services.Remove(services.Single(d => PackageOf(d) == package.Manifest.Code && d.ServiceType == typeof(LocalizationPackage)));
            services.AddSingleton(package);
        });

        var real = await CreateAdministratorAsync();
        await OrganizationTestData.CreateStructureAsync(api.Database.AppServices, real.TenantId);
        using var customer = preview.ClientFor(real);
        (await PackagesAsync(customer)).ShouldBe(["co"]);

        // Venezuela, en vista previa de verdad, tampoco se activa aunque se conozca su código.
        await RefusedAsync(customer, "PUT",
            await CompanyRouteAsync(customer), await CompanyAsync(customer, "ve", null), "organization.company.localization_invalid");

        // XX no es un país de ISO 3166-1: sin su paquete ni siquiera existe.
        await RefusedAsync(customer, "PUT",
            await CompanyRouteAsync(customer), await CompanyAsync(customer, "xx", version), "organization.company.country_invalid");

        await ShouldOfferAsync(customer, colombia: true, other: false);

        var test = await CreateAdministratorAsync(isTest: true);
        await OrganizationTestData.CreateStructureAsync(api.Database.AppServices, test.TenantId);
        using var tester = preview.ClientFor(test);
        (await PackagesAsync(tester)).ShouldBe(["co", "ve", "xx"], ignoreOrder: true);
        await ShouldOfferAsync(tester, colombia: true, other: false);
        await ActivateAsync(tester, "xx", version);
        await ShouldOfferAsync(tester, colombia: false, other: true);
    }

    private async Task<TestUser> CreateAdministratorAsync(bool isTest = false) => await IdentityTestData.CreateUserAsync(
        api.Database.AppServices, await api.Database.CreateTenantAsync(plan: "sme", isTest: isTest), administrator: true);

    /// <summary>Con una empresa colombiana que aún no activó su paquete.</summary>
    private async Task<HttpClient> ClientWithCompanyAsync()
    {
        var admin = await CreateAdministratorAsync();
        await OrganizationTestData.CreateStructureAsync(api.Database.AppServices, admin.TenantId);
        return api.Api.ClientFor(admin);
    }

    private static async Task ShouldOfferAsync(HttpClient client, bool colombia, bool other)
    {
        var parties = await SendAsync(client, "GET", Options[0]);
        var countries = parties.GetProperty("idTypes").EnumerateArray().Select(t => t.GetProperty("country").GetString()).OfType<string>().Distinct();
        var attributes = parties.GetProperty("taxAttributes").EnumerateArray().Select(a => a.GetProperty("key").GetString()!);
        var categories = await SendAsync(client, "GET", Options[1]);
        var taxes = categories.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("key").GetString()!);
        var withholdings = categories.GetProperty("withholdingItems").EnumerateArray().Select(c => c.GetProperty("key").GetString()!);
        var providers = (await SendAsync(client, "GET", Options[2])).GetProperty("providers").EnumerateArray().Select(p => p.GetString()!).ToList();

        (countries.Contains("CO"), countries.Contains("XX")).ShouldBe((colombia, other));
        foreach (var keys in new[] { attributes, taxes, withholdings })
        {
            (keys.Any(k => k.StartsWith("co.", StringComparison.Ordinal)), keys.Any(k => k.StartsWith("xx.", StringComparison.Ordinal)))
                .ShouldBe((colombia, other));
        }

        // La plantilla no trae fuente de tasas; la de Colombia se ve solo donde se trabaja en Colombia.
        ColombianProviders.Any(providers.Contains).ShouldBe(colombia);
        parties.GetProperty("idTypes").EnumerateArray().Select(t => t.GetProperty("code").GetString()).ShouldContain("tax_id", "Las genéricas son de todos.");
    }

    private static IReadOnlyList<string> ColombianProviders { get; } =
        [.. AssemblyOf("co").GetTypes().Where(t => t.IsAssignableTo(typeof(IExchangeRateProvider))).Select(CodeOf)];

    /// <summary>El código es constante: no hace falta construir la fuente con su cliente HTTP.</summary>
    private static string CodeOf(Type provider) =>
        (string)provider.GetProperty(nameof(IExchangeRateProvider.Code))!.GetValue(System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(provider))!;

    private static async Task<IEnumerable<string?>> PackagesAsync(HttpClient client) =>
        (await SendAsync(client, "GET", OrganizationOptions)).GetProperty("localizationPackages").EnumerateArray().Select(p => p.GetProperty("code").GetString());

    private static async Task ActivateAsync(HttpClient client, string code, string? version = null) =>
        await SendAsync(client, "PUT", await CompanyRouteAsync(client), await CompanyAsync(client, code, version));

    private static async Task<string> CompanyRouteAsync(HttpClient client) =>
        "/api/v1/organization/companies/" + (await StoredCompanyAsync(client)).GetProperty("id").GetGuid();

    private static async Task<JsonElement> StoredCompanyAsync(HttpClient client) =>
        (await SendAsync(client, "GET", "/api/v1/organization/companies")).GetProperty("items").EnumerateArray().Single();

    /// <summary>La única empresa del tenant, con el país, la moneda y los datos del perfil de ese paquete.</summary>
    private static async Task<object> CompanyAsync(HttpClient client, string code, string? version)
    {
        var (manifest, profile) = (GoldenFiles.PackageOf(code).Manifest, GoldenFiles.ProfileOf(code)!.Company);
        await SendAsync(client, "PUT", $"/api/v1/currencies/{manifest.Formats.BaseCurrency}", new { rounding = "half_up", isActive = true });
        return new
        {
            legalName = "Empresa", countryCode = manifest.Country, baseCurrency = manifest.Formats.BaseCurrency, taxIdType = profile.TaxIdType,
            taxId = profile.TaxId, localizationPackage = code, localizationVersion = version ?? manifest.Version.ToString(), ext = profile.Ext,
            isActive = true, rowVersion = VersionOf(await StoredCompanyAsync(client)),
        };
    }

    private static uint VersionOf(JsonElement stored) => stored.GetProperty("rowVersion").GetUInt32();

    private static object Party(string idType, string number, uint? rowVersion = null) =>
        new { kind = "organization", idType, idNumber = number, legalName = "Tercero", isActive = true, rowVersion };

    private static object Product(string name, string? taxCategory, string? withholdingCategory, uint? rowVersion = null) =>
        new
        {
            type = "stockable", baseUnit = "unit", sku = name, name, taxCategory, withholdingCategory, isActive = true, rowVersion, tracksLots = false, tracksSerials = false,
            tracksExpiry = false, isWeighable = false, costingMethod = "average",
        };

    private static async Task<JsonElement> SendAsync(HttpClient client, string method, string route, object? body = null)
    {
        using var response = await AccessTestData.SendAsync(client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue($"{method} {route}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task RefusedAsync(HttpClient client, string method, string route, object body, string code) =>
        await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(client, method, route, body), HttpStatusCode.BadRequest, code);

    /// <summary>Quita de la Api los demás paquetes, como si nunca se hubieran instalado.</summary>
    private static void KeepOnly(IServiceCollection services, string code)
    {
        foreach (var descriptor in services.Where(d => PackageOf(d) is { } package && package != code).ToList())
        {
            services.Remove(descriptor);
        }
    }

    /// <summary>Paquete al que pertenece un registro; <c>null</c> si no es de ninguno.</summary>
    private static string? PackageOf(ServiceDescriptor descriptor) => descriptor switch
    {
        { IsKeyedService: true } => null,
        { ImplementationInstance: LocalizationPackage package } => package.Manifest.Code,
        { ImplementationInstance: PackageExtension extension } => extension.Package,
        { ImplementationType: { } type } when descriptor.ServiceType == typeof(IPartyIdValidator) || descriptor.ServiceType == typeof(IExchangeRateProvider) =>
            GoldenFiles.Packages.Select(p => p.Manifest.Code).SingleOrDefault(c => AssemblyOf(c) == type.Assembly),
        _ => null,
    };

    private static Assembly AssemblyOf(string code) =>
        AppDomain.CurrentDomain.GetAssemblies().Single(a => string.Equals(a.GetName().Name, "Erp.Localization." + code, StringComparison.OrdinalIgnoreCase));

    /// <summary>El mismo paquete, en una versión en construcción y en vista previa.</summary>
    private static LocalizationPackage AsPreview(Assembly assembly)
    {
        var files = assembly.GetManifestResourceNames()
            .Where(n => n == "manifest.json" || n.StartsWith("Seeds/", StringComparison.Ordinal))
            .ToDictionary(
                n => n.Replace("Seeds/1.", "Seeds/0.", StringComparison.Ordinal),
                n =>
                {
                    using var reader = new StreamReader(assembly.GetManifestResourceStream(n)!);
                    return Regex.Replace(reader.ReadToEnd(), """(?<="version": ")1(\.\d+\.\d+")""", """0$1, "preview": true""");
                },
                StringComparer.Ordinal);
        var package = LocalizationPackage.Parse("vista previa", files);
        package.Manifest.Preview.ShouldBeTrue();
        return package;
    }
}
