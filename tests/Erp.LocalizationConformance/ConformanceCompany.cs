using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Support;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.LocalizationConformance;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Localization.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

[assembly: AssemblyFixture(typeof(ConformanceApi))]

namespace Erp.LocalizationConformance;

/// <summary>Erp.Api con todos los paquetes del repositorio instalados y una empresa por paquete. La comparte toda la suite.</summary>
public sealed class ConformanceApi : IAsyncLifetime
{
    private readonly ConcurrentDictionary<string, Lazy<Task<ConformanceCompany>>> _companies = new(StringComparer.Ordinal);

    public PostgresFixture Database { get; } = new();

    public IdentityApiFactory Api { get; private set; } = null!;

    /// <summary>Todo lo que escribió la Api en su log, para comprobar lo que nunca debe estar.</summary>
    internal RecordedLogs Logs { get; } = new();

    /// <summary>El correo y los archivos de los documentos electrónicos.</summary>
    internal FakeDelivery Delivery { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await Database.InitializeAsync();
        Api = new IdentityApiFactory(Database, configure: services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton<ILoggerProvider>(Logs);
            services.Replace(ServiceDescriptor.Scoped<ICurrentUser, RequestOrWorkerUser>());
            Delivery.AddTo(services);
        });
        await AccessTestData.SynchronizeAsync(Api.Services);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var company in _companies.Values.Where(c => c.Value.IsCompletedSuccessfully))
        {
            (await company.Value).Dispose();
        }

        await Api.DisposeAsync();
        await Database.DisposeAsync();
    }

    /// <summary>
    /// La empresa del perfil del paquete, con lo que cambie el caso, ya con series, un producto y existencias. Los casos que piden lo
    /// mismo la comparten: solo calculan.
    /// </summary>
    internal Task<ConformanceCompany> CompanyAsync(
        string code, SampleCompany? company = null, SampleParty? party = null, IReadOnlyList<GoldenRate>? rates = null) => _companies.GetOrAdd(
        JsonSerializer.Serialize(new { code, company, party, rates }),
        _ => new Lazy<Task<ConformanceCompany>>(async () =>
        {
            var created = await ConformanceCompany.CreateAsync(this, code, company, party);
            await created.RegisterRatesAsync(rates ?? []);
            return created;
        })).Value;

    /// <summary>El de la petición o, fuera de ella, uno fijo como el del worker.</summary>
    private sealed class RequestOrWorkerUser(IHttpContextAccessor accessor) : ICurrentUser
    {
        private static readonly Guid Worker = Guid.CreateVersion7();

        public Guid UserId => accessor.HttpContext is { } request ? Guid.Parse(request.User.FindFirst("sub")!.Value) : Worker;
    }
}

/// <summary>
/// Una empresa de un tenant nuevo con el paquete activado como lo haría un usuario (por la Api) y sus datos aplicados como lo hace
/// el worker.
/// </summary>
internal sealed class ConformanceCompany : IDisposable
{
    private readonly ConformanceApi _api;

    /// <summary>Las que ya activó <see cref="RegisterRatesAsync"/>.</summary>
    private readonly HashSet<string> _currencies = new(StringComparer.Ordinal);

    /// <summary>Las que ya registró: varios casos pueden pedir la misma.</summary>
    private readonly HashSet<GoldenRate> _rates = [];

    private ConformanceCompany(ConformanceApi api, HttpClient client, InventoryScenario stock, LocalizationPackage package, PackageProfile profile) =>
        (_api, Client, Stock, Package, Profile) = (api, client, stock, package, profile);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public HttpClient Client { get; }

    public InventoryScenario Stock { get; }

    public LocalizationPackage Package { get; }

    public PackageProfile Profile { get; }

    public Product Product { get; private set; } = null!;

    /// <summary>Cliente y proveedor a la vez.</summary>
    public Guid Party { get; private set; }

    public Guid Company => Stock.Structure.Company;

    public Guid Branch => Stock.Structure.BranchA;

    public string Currency => Package.Manifest.Formats.BaseCurrency;

    public ActivePackage Active => new(Package.Manifest.Code, Package.Manifest.Version);

    public static async Task<ConformanceCompany> CreateAsync(
        ConformanceApi api, string code, SampleCompany? company = null, SampleParty? party = null, string plan = "sme")
    {
        var package = GoldenFiles.PackageOf(code);
        var profile = GoldenFiles.ProfileOf(code) ?? PackageProfile.Generic(code);
        var admin = await IdentityTestData.CreateUserAsync(
            api.Database.AppServices, await api.Database.CreateTenantAsync(plan: plan, isTest: package.Manifest.Preview), administrator: true);
        var created = new ConformanceCompany(
            api, api.Api.CreateDefaultClient(new RenewedToken(admin)), await InventoryScenario.CreateAsync(api.Database, admin.TenantId), package, profile);
        await created.ActivateAsync(company);
        await created.SeedAsync();
        await created.CreatePartyAsync(party);
        await created.Stock.NumberAsync(DocumentFlows.Types);
        await created.CreateProductAsync();
        return created;
    }

    /// <summary>Otra empresa del mismo tenant, con otro paquete y su propio tercero. Comparte el cliente HTTP: no se libera aparte.</summary>
    public async Task<ConformanceCompany> AddCompanyAsync(string code)
    {
        var added = new ConformanceCompany(
            _api, Client, await InventoryScenario.CreateAsync(_api.Database, Stock.TenantId), GoldenFiles.PackageOf(code),
            GoldenFiles.ProfileOf(code) ?? PackageProfile.Generic(code));
        await added.ActivateAsync(null);
        (await InScopeAsync((s, ct) => s.GetRequiredService<IPackageSeeder>().SeedAsync(ct))).ShouldAllBe(r => r.Error == null);
        await added.CreatePartyAsync(null);
        return added;
    }

    public void Dispose() => Client.Dispose();

    /// <summary>
    /// Un token nuevo en cada petición, como los renueva el navegador: las empresas se comparten durante toda la suite, que dura más que uno.
    /// </summary>
    private sealed class RenewedToken(TestUser user) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.CreateToken(
                user.Subject, user.TenantId, extraClaims: new Dictionary<string, object> { ["email"] = user.Email }));
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>En un alcance del tenant, con los servicios de la Api: son los que tienen los paquetes.</summary>
    public Task<T> InScopeAsync<T>(Func<IServiceProvider, CancellationToken, Task<T>> work) =>
        _api.Api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(Stock.TenantId, work, Ct);

    /// <summary>Con el tenant ya fijado, como recibe un mensaje un handler del worker.</summary>
    public Task InTenantAsync(Func<ITenantContext, TenantScopeFactory, Task> work) =>
        _api.Api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            Stock.TenantId, (services, _) => work(services.GetRequiredService<ITenantContext>(), services.GetRequiredService<TenantScopeFactory>()), Ct);

    /// <summary>Producto con la categoría fiscal del perfil, precio de venta y existencias.</summary>
    private async Task CreateProductAsync()
    {
        var product = await Stock.CreateProductAsync("CONF");
        if (Profile.TaxCategory is { } category)
        {
            await Stock.ScalarAsync<int>("UPDATE catalog.products SET tax_category = @category WHERE id = @Id RETURNING 1", new { category, product.Id });
        }

        var list = await SendAsync(
            "POST", "/api/v1/catalog/price-lists", new { name = "General", currency = Currency, pricesIncludeTax = false, isDefault = true, isActive = true });
        await SendAsync("POST", "/api/v1/catalog/prices", new
        {
            priceListId = list.GetProperty("id").GetGuid(), productId = product.Id, unit = "unit", price = "19.99", validFrom = "2020-01-01",
        });
        await Stock.StockAsync(InventoryScenario.Line(product, Stock.A, 1000));
        Product = product;
    }

    /// <summary>Tasas de otras monedas hacia la de la empresa, en el orden en que se registran.</summary>
    public async Task RegisterRatesAsync(IReadOnlyList<GoldenRate> rates)
    {
        foreach (var currency in rates.Select(r => r.From).Where(_currencies.Add))
        {
            await SendAsync("PUT", $"/api/v1/currencies/{currency}", new { rounding = "half_up", isActive = true });
        }

        foreach (var rate in rates.Where(_rates.Add))
        {
            await SendAsync("POST", "/api/v1/currencies/rates", new
            {
                from = rate.From, to = Currency, rateType = rate.RateType, valueDate = rate.Date, valueTime = rate.Time, rate = rate.Rate,
            });
        }
    }

    /// <summary>Espera éxito y devuelve el cuerpo.</summary>
    public async Task<JsonElement> SendAsync(string method, string route, object? body)
    {
        using var response = await AccessTestData.SendAsync(Client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue($"{method} {route}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    public async Task<T> SendAsync<T>(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(Client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue($"{method} {route}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    /// <summary>Espera un rechazo y devuelve su código.</summary>
    public async Task<string> RefusedAsync(string method, string route, object body)
    {
        using var response = await AccessTestData.SendAsync(Client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("code").GetString()!;
    }

    private async Task ActivateAsync(SampleCompany? changes)
    {
        (await Stock.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM pg_timezone_names WHERE name = @TimeZone)", new { Package.Manifest.Formats.TimeZone }))
            .ShouldBeTrue("El manifiesto tiene una zona horaria desconocida.");
        await SendAsync("PUT", $"/api/v1/currencies/{Currency}", new { rounding = "half_up", isActive = true });
        var route = $"/api/v1/organization/companies/{Company}";
        var stored = (await SendAsync("GET", "/api/v1/organization/companies", null)).GetProperty("items").EnumerateArray()
            .Single(c => c.GetProperty("id").GetGuid() == Company);
        await SendAsync("PUT", route, new
        {
            legalName = "Empresa " + Package.Manifest.Code,
            countryCode = Package.Manifest.Country,
            baseCurrency = Currency,
            taxIdType = changes?.TaxIdType ?? Profile.Company.TaxIdType,
            taxId = changes?.TaxId ?? Profile.Company.TaxId,
            localizationPackage = Package.Manifest.Code,
            localizationVersion = Package.Manifest.Version.ToString(),
            ext = Merge(Profile.Company.Ext, changes?.Ext),
            isActive = true,
            rowVersion = stored.GetProperty("rowVersion").GetUInt32(),
        });
        if ((changes?.Municipality ?? Profile.Company.Municipality) is { } municipality)
        {
            await Stock.ScalarAsync<int>(
                "UPDATE organization.branch SET municipality_code = @municipality WHERE id = @Branch RETURNING 1", new { municipality, Branch });
        }
    }

    private async Task SeedAsync()
    {
        var first = await InScopeAsync((s, ct) => s.GetRequiredService<IPackageSeeder>().SeedAsync(ct));
        first.ShouldHaveSingleItem().Error.ShouldBeNull();
        first[0].Status.ShouldBeOneOf(PackageSeedStatus.Applied, PackageSeedStatus.Unchanged);

        var again = await InScopeAsync((s, ct) => s.GetRequiredService<IPackageSeeder>().SeedAsync(ct));
        (again.Single().Status, again[0].Kept.Count).ShouldBe((PackageSeedStatus.Unchanged, 0), "Aplicar dos veces el mismo paquete no cambia nada.");
    }

    private async Task CreatePartyAsync(SampleParty? changes)
    {
        var created = await SendAsync("POST", "/api/v1/parties", new
        {
            kind = "organization",
            idType = changes?.IdType ?? Profile.Party.IdType,
            idNumber = changes?.IdNumber ?? Profile.Party.IdNumber,
            legalName = "Tercero " + Package.Manifest.Code,
            isActive = true,
        });
        Party = created.GetProperty("id").GetGuid();
        await SendAsync("PUT", $"/api/v1/parties/{Party}/roles/customer", new { isActive = true, paymentTermDays = 30 });
        await SendAsync("PUT", $"/api/v1/parties/{Party}/roles/supplier", new { isActive = true, paymentTermDays = 30 });
        foreach (var (key, value) in Merge(Profile.Party.Attributes, changes?.Attributes))
        {
            await SendAsync("POST", $"/api/v1/parties/{Party}/tax-attributes", new { key, value, validFrom = "2000-01-01" });
        }
    }

    private static Dictionary<string, string> Merge(IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string>? changes)
    {
        var merged = new Dictionary<string, string>(values, StringComparer.Ordinal);
        foreach (var (key, value) in changes ?? new Dictionary<string, string>())
        {
            merged[key] = value;
        }

        return merged;
    }
}
