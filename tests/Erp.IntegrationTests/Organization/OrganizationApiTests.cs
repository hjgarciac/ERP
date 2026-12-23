using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Currencies.Endpoints;
using Erp.Modules.Organization;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Endpoints;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Organization;

/// <summary>Empresas, sucursales, almacenes, ubicaciones y series con Erp.Api y PostgreSQL reales.</summary>
public sealed class OrganizationApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Denied = "auth.permission_denied";
    private const string OutOfScope = "auth.scope_denied";
    private const string Conflict = "concurrency.conflict";

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(
            fixture,
            configure: services => services.AddDocumentTypes("sales", new DocumentTypeDefinition("sales.invoice"), new DocumentTypeDefinition("sales.receipt")));
        _admin = await CreateAdministratorAsync("sme");
        _client = _api.ClientFor(_admin);
        await EnableCurrencyAsync(_client, "COP");
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task The_whole_structure_is_created_listed_and_changed()
    {
        var company = await CreateCompanyAsync(new { taxIdType = "31", taxId = "900-1", taxIdCheckDigit = "7" });
        (company.LegalName, company.CountryCode, company.TaxId, company.Ext.ValueKind).ShouldBe(("Empresa Uno", "CO", "900-1", JsonValueKind.Object));
        var branch = await CreateBranchAsync(company.Id, "bog");
        (branch.Code, branch.TimeZone).ShouldBe(("BOG", "America/Bogota"));
        var warehouse = await CreateWarehouseAsync(branch.Id, "PRINCIPAL", type: "transit", negative: true);
        (warehouse.Type, warehouse.AllowsNegativeStock).ShouldBe(("transit", true));
        var zone = await CreateLocationAsync(warehouse.Id, "Z1");
        await CreateLocationAsync(warehouse.Id, "E1", zone.Id);

        (await ListAsync<CompanyResponse>(OrganizationEndpoints.CompaniesRoute)).Single().Id.ShouldBe(company.Id);
        (await ListAsync<BranchResponse>($"{OrganizationEndpoints.BranchesRoute}?companyId={company.Id}")).Single().Id.ShouldBe(branch.Id);
        (await ListAsync<WarehouseResponse>($"{OrganizationEndpoints.WarehousesRoute}?branchId={branch.Id}")).Single().Id.ShouldBe(warehouse.Id);
        (await ListAsync<LocationResponse>(LocationsOf(warehouse.Id))).Select(l => (l.Code, l.HasChildren)).ShouldBe([("Z1", true)]);
        (await ListAsync<LocationResponse>($"{LocationsOf(warehouse.Id)}?parentId={zone.Id}")).Select(l => (l.Code, l.HasChildren)).ShouldBe([("E1", false)]);

        var route = $"{OrganizationEndpoints.BranchesRoute}/{branch.Id}";
        var changed = await OkAsync<BranchResponse>("PUT", route, Branch("BOG", "America/Caracas", rowVersion: branch.RowVersion, municipalityCode: " 11001 "));
        (branch.MunicipalityCode, changed.MunicipalityCode, changed.TimeZone).ShouldBe((null, "11001", "America/Caracas"));
        (await CodeAsync("PUT", route, HttpStatusCode.Conflict, Branch("BOG", rowVersion: branch.RowVersion))).ShouldBe(Conflict);
        (await CodeAsync("PUT", route, HttpStatusCode.Conflict, Branch("BOG"))).ShouldBe(Conflict);

        var context = await GetAsync<OrganizationContextResponse>(OrganizationEndpoints.Route + "/context");
        context.Branches.Single().ShouldBe(new ContextBranchResponse(branch.Id, company.Id, "BOG", "Sucursal BOG", "America/Caracas", true));
        var options = await GetAsync<OrganizationOptionsResponse>(OrganizationEndpoints.Route + "/options");
        (options.Currencies.Single(), options.DocumentTypes.Count, options.LocalizationPackages.Count).ShouldBe(
            ("COP", 17, 1),
            "Los dos de la prueba, los siete de ventas, los siete de compras menos la factura de la prueba, y recibo y egreso de cartera.");
    }

    [Fact]
    public async Task Activating_a_localization_package_or_changing_its_version_is_announced_once()
    {
        const string Version = "0.2.0";
        var ext = new Dictionary<string, string>
        {
            ["co.vat_regime"] = "responsible", ["co.income_regime"] = "filer", ["co.withholding_agent"] = "yes",
        };
        var company = await CreateCompanyAsync(new { localizationPackage = "co", localizationVersion = Version, ext });
        (company.LocalizationPackage, company.LocalizationVersion).ShouldBe(("co", Version));

        var route = $"{OrganizationEndpoints.CompaniesRoute}/{company.Id}";
        await OkAsync<CompanyResponse>("PUT", route, Company(new
        {
            legalName = "Otro nombre", localizationPackage = "co", localizationVersion = Version, ext, rowVersion = company.RowVersion,
        }));

        _api.Published.Events.OfType<CompanyLocalizationChanged>().ShouldBe([new CompanyLocalizationChanged(company.Id, "co", Version)]);
    }

    [Fact]
    public async Task What_is_not_valid_is_rejected_with_its_own_code()
    {
        var company = await CreateCompanyAsync(new { taxIdType = "31", taxId = "900-1" });
        var branch = await CreateBranchAsync(company.Id, "BOG");

        // Inactivas: el plan de prueba solo admite una activa, y ese límite se comprueba antes que los datos.
        (await CodeAsync("POST", OrganizationEndpoints.CompaniesRoute, HttpStatusCode.BadRequest, Company(new { isActive = false, baseCurrency = "USD" })))
            .ShouldBe("organization.company.currency_not_enabled");
        (await CodeAsync("POST", OrganizationEndpoints.CompaniesRoute, HttpStatusCode.BadRequest, Company(new { isActive = false, countryCode = "XX" })))
            .ShouldBe("organization.company.country_invalid");
        (await CodeAsync("POST", OrganizationEndpoints.CompaniesRoute, HttpStatusCode.BadRequest, Company(new { isActive = false, ext = new { a = 1 } })))
            .ShouldBe("organization.company.ext_invalid");
        (await CodeAsync("POST", OrganizationEndpoints.BranchesRoute, HttpStatusCode.Conflict, Branch("bog", companyId: company.Id)))
            .ShouldBe("organization.structure.code_taken");
        (await CodeAsync("POST", OrganizationEndpoints.BranchesRoute, HttpStatusCode.BadRequest, Branch("X", "America/Macondo", company.Id)))
            .ShouldBe("organization.branch.time_zone_invalid");
        (await CodeAsync("POST", OrganizationEndpoints.BranchesRoute, HttpStatusCode.BadRequest, Branch("X", companyId: company.Id, municipalityCode: new string('1', 21))))
            .ShouldBe("validation.failed");
        (await CodeAsync("POST", OrganizationEndpoints.BranchesRoute, HttpStatusCode.NotFound, Branch("X", companyId: Guid.NewGuid())))
            .ShouldBe("organization.company.not_found");
        (await CodeAsync(
            "POST", OrganizationEndpoints.WarehousesRoute, HttpStatusCode.BadRequest,
            new { branchId = branch.Id, code = "X", name = "X", type = "typo", allowsNegativeStock = false, isActive = true }))
            .ShouldBe("validation.failed");
    }

    [Fact]
    public async Task Locations_move_inside_their_warehouse_without_forming_cycles()
    {
        var branch = await CreateBranchAsync((await CreateCompanyAsync()).Id, "BOG");
        var (first, second) = (await CreateWarehouseAsync(branch.Id, "W1"), await CreateWarehouseAsync(branch.Id, "W2"));
        var zone = await CreateLocationAsync(first.Id, "Z1");
        var aisle = await CreateLocationAsync(first.Id, "P1", zone.Id);
        var shelf = await CreateLocationAsync(first.Id, "E1", aisle.Id);
        var foreign = await CreateLocationAsync(second.Id, "Z1");
        object Change(LocationResponse l, Guid? parent) => new { parentId = parent, code = l.Code, name = l.Name, isActive = true, rowVersion = l.RowVersion };

        (await CodeAsync("PUT", LocationRoute(zone.Id), HttpStatusCode.BadRequest, Change(zone, shelf.Id))).ShouldBe("organization.location.cycle");
        (await CodeAsync("PUT", LocationRoute(shelf.Id), HttpStatusCode.BadRequest, Change(shelf, foreign.Id)))
            .ShouldBe("organization.location.parent_invalid");

        using var moved = await SendAsync("PUT", LocationRoute(aisle.Id), Change(aisle, null));
        moved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ListAsync<LocationResponse>(LocationsOf(first.Id))).Select(l => (l.Code, l.HasChildren)).ShouldBe([("P1", true), ("Z1", false)]);
    }

    [Fact]
    public async Task The_structure_is_deactivated_from_the_bottom_up()
    {
        var company = await CreateCompanyAsync();
        var branch = await CreateBranchAsync(company.Id, "BOG");
        var warehouse = await CreateWarehouseAsync(branch.Id, "W1");
        var companyRoute = $"{OrganizationEndpoints.CompaniesRoute}/{company.Id}";
        var branchRoute = $"{OrganizationEndpoints.BranchesRoute}/{branch.Id}";
        const string HasChildren = "organization.structure.has_active_children";

        (await CodeAsync("PUT", companyRoute, HttpStatusCode.Conflict, Company(new { isActive = false, rowVersion = company.RowVersion }))).ShouldBe(HasChildren);
        (await CodeAsync("PUT", branchRoute, HttpStatusCode.Conflict, Branch("BOG", rowVersion: branch.RowVersion, isActive: false))).ShouldBe(HasChildren);

        await OkAsync<WarehouseResponse>("PUT", $"{OrganizationEndpoints.WarehousesRoute}/{warehouse.Id}", new
        {
            code = "W1", name = "W1", type = "normal", allowsNegativeStock = false, isActive = false, rowVersion = warehouse.RowVersion,
        });
        await OkAsync<BranchResponse>("PUT", branchRoute, Branch("BOG", rowVersion: branch.RowVersion, isActive: false));
        (await CodeAsync("POST", OrganizationEndpoints.WarehousesRoute, HttpStatusCode.Conflict, Warehouse(branch.Id, "W2")))
            .ShouldBe("organization.structure.parent_inactive");
        await OkAsync<CompanyResponse>("PUT", companyRoute, Company(new { isActive = false, rowVersion = company.RowVersion }));
    }

    [Fact]
    public async Task The_plan_limits_companies_branches_and_warehouses_even_if_created_at_the_same_time()
    {
        using var basic = _api.ClientFor(await CreateAdministratorAsync("entrepreneur"));
        await EnableCurrencyAsync(basic, "COP");

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            AccessTestData.SendAsync(basic, "POST", OrganizationEndpoints.CompaniesRoute, Company())));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        var company = (await basic.GetFromJsonAsync<CursorPage<CompanyResponse>>(OrganizationEndpoints.CompaniesRoute, Ct))!.Items.Single();
        async Task<string> FailAsync(string route, object body)
        {
            using var response = await AccessTestData.SendAsync(basic, "POST", route, body);
            response.IsSuccessStatusCode.ShouldBeFalse();
            return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!;
        }

        (await FailAsync(OrganizationEndpoints.CompaniesRoute, Company())).ShouldBe("organization.company.limit_reached");
        using var created = await AccessTestData.SendAsync(basic, "POST", OrganizationEndpoints.BranchesRoute, Branch("A", companyId: company.Id));
        var branch = (await created.Content.ReadFromJsonAsync<BranchResponse>(Ct))!;
        (await FailAsync(OrganizationEndpoints.BranchesRoute, Branch("B", companyId: company.Id))).ShouldBe("organization.branch.limit_reached");
        (await AccessTestData.SendAsync(basic, "POST", OrganizationEndpoints.WarehousesRoute, Warehouse(branch.Id, "W1"))).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await FailAsync(OrganizationEndpoints.WarehousesRoute, Warehouse(branch.Id, "W2"))).ShouldBe("organization.warehouse.multi_warehouse_required");
    }

    [Fact]
    public async Task A_series_in_use_only_changes_its_end_its_alerts_and_its_status()
    {
        var branch = await CreateBranchAsync((await CreateCompanyAsync()).Id, "BOG");
        var series = await CreateSeriesAsync(Series(branch.Id));
        (series.NextNumber, series.InUse, series.Remaining, series.Alerts.Count).ShouldBe((1, false, 100, 0));
        (await CodeAsync("POST", NumberingEndpoints.Route, HttpStatusCode.Conflict, Series(branch.Id, "FV2", from: 100, to: 200)))
            .ShouldBe("organization.numbering.range_overlap");
        await CreateSeriesAsync(Series(branch.Id, "FV3", from: 101, to: 200));
        await IssueAsync(series.Id);

        var route = $"{NumberingEndpoints.Route}/{series.Id}";
        (await CodeAsync("PUT", route, HttpStatusCode.Conflict, Series(branch.Id, prefix: "ZZ", version: series.Version)))
            .ShouldBe("organization.numbering.in_use");
        // Numerar no cambia la versión: quien editaba puede guardar.
        var changed = await OkAsync<NumberingSeriesResponse>("PUT", route, Series(branch.Id, to: 50, alertPercent: 1, version: series.Version));
        (changed.RangeTo, changed.NextNumber, changed.InUse).ShouldBe((50, 2, true));
        changed.Alerts.ShouldBe(["running_out"]);
        (await CodeAsync("PUT", route, HttpStatusCode.Conflict, Series(branch.Id, version: series.Version))).ShouldBe(Conflict);
        (await GetAsync<NumberingAlertsResponse>(NumberingEndpoints.Route + "/alerts")).Items.Select(s => s.Id).ShouldBe([series.Id]);
        (await CodeAsync("PUT", $"{OrganizationEndpoints.CompaniesRoute}/{series.CompanyId}", HttpStatusCode.Conflict, Company(new
        {
            countryCode = "PE", rowVersion = (await ListAsync<CompanyResponse>(OrganizationEndpoints.CompaniesRoute)).Single().RowVersion,
        }))).ShouldBe("organization.company.in_use");
    }

    [Fact]
    public async Task A_role_in_a_branch_reaches_its_warehouses_and_nothing_else()
    {
        var company = await CreateCompanyAsync();
        var (a, b) = (await CreateBranchAsync(company.Id, "A"), await CreateBranchAsync(company.Id, "B"));
        var (inA, inB) = (await CreateWarehouseAsync(a.Id, "WA"), await CreateWarehouseAsync(b.Id, "WB"));
        var (seriesA, seriesB) = (await CreateSeriesAsync(Series(a.Id, "SA", "SA")), await CreateSeriesAsync(Series(b.Id, "SB", "SB")));
        var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        var role = await AccessTestData.CreateRoleAsync(
            _client, "Jefe de sucursal",
            [
                OrganizationPermissions.StructureRead, OrganizationPermissions.BranchesManage, OrganizationPermissions.WarehousesManage,
                OrganizationPermissions.LocationsManage, OrganizationPermissions.NumberingRead, OrganizationPermissions.NumberingManage,
            ]);
        await AccessTestData.AssignAsync(_client, member.Id, role.Id, "branch", a.Id);
        using var client = _api.ClientFor(member);

        (await ListAsync<BranchResponse>(OrganizationEndpoints.BranchesRoute, client)).Select(x => x.Id).ShouldBe([a.Id]);
        (await ListAsync<WarehouseResponse>(OrganizationEndpoints.WarehousesRoute, client)).Select(x => x.Id).ShouldBe([inA.Id]);
        (await ListAsync<CompanyResponse>(OrganizationEndpoints.CompaniesRoute, client)).ShouldBeEmpty("Ver la sucursal no es ver la ficha de la empresa.");
        (await ListAsync<NumberingSeriesResponse>(NumberingEndpoints.Route, client)).Select(x => x.Id).ShouldBe([seriesA.Id]);
        (await client.GetAsync(LocationsOf(inA.Id), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AccessTestData.SendAsync(client, "POST", OrganizationEndpoints.WarehousesRoute, Warehouse(a.Id, "WA2"))).StatusCode.ShouldBe(HttpStatusCode.Created);
        // El selector sí necesita el nombre de la empresa que la contiene.
        var context = (await client.GetFromJsonAsync<OrganizationContextResponse>(OrganizationEndpoints.Route + "/context", Ct))!;
        (context.Companies.Single().Id, context.Branches.Single().Id, context.Warehouses.Count).ShouldBe((company.Id, a.Id, 2));

        foreach (var (method, route, body) in new (string, string, object?)[]
                 {
                     ("GET", LocationsOf(inB.Id), null),
                     ("POST", LocationsOf(inB.Id), new { code = "X", name = "X", isActive = true }),
                     ("PUT", $"{OrganizationEndpoints.BranchesRoute}/{b.Id}", Branch("B", rowVersion: b.RowVersion)),
                     ("PUT", $"{OrganizationEndpoints.WarehousesRoute}/{inB.Id}", Warehouse(b.Id, "WB")),
                     ("POST", OrganizationEndpoints.WarehousesRoute, Warehouse(b.Id, "WB2")),
                     ("POST", OrganizationEndpoints.BranchesRoute, Branch("C", companyId: company.Id)),
                     ("POST", NumberingEndpoints.Route, Series(b.Id, "S3", "S3")),
                     ("PUT", $"{NumberingEndpoints.Route}/{seriesB.Id}", Series(b.Id, "SB", "SB", version: 1)),
                 })
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(client, method, route, body), HttpStatusCode.Forbidden, OutOfScope);
        }
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read_nor_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));

        foreach (var (method, route, body) in EveryEndpoint(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()))
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(member, method, route, body), HttpStatusCode.Forbidden, Denied);
        }

        var context = (await member.GetFromJsonAsync<OrganizationContextResponse>(OrganizationEndpoints.Route + "/context", Ct))!;
        (context.Companies.Count + context.Branches.Count + context.Warehouses.Count).ShouldBe(0);
        using var anonymous = _api.CreateClient();
        (await anonymous.GetAsync(OrganizationEndpoints.Route + "/context", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync(OrganizationEndpoints.Route + "/options", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_changes_anything()
    {
        var company = await CreateCompanyAsync();
        var branch = await CreateBranchAsync(company.Id, "BOG");
        var warehouse = await CreateWarehouseAsync(branch.Id, "W1");
        var location = await CreateLocationAsync(warehouse.Id, "Z1");
        var series = await CreateSeriesAsync(Series(branch.Id));
        var outsider = await CreateAdministratorAsync("sme");
        using var intruder = _api.ClientFor(outsider);
        await EnableCurrencyAsync(intruder, "COP");

        foreach (var (method, route, body) in EveryEndpoint(company.Id, branch.Id, warehouse.Id, location.Id, series.Id))
        {
            using var response = await AccessTestData.SendAsync(intruder, method, route, body);
            var text = await response.Content.ReadAsStringAsync(Ct);
            if (method == "GET" && response.IsSuccessStatusCode)
            {
                JsonSerializer.Deserialize<JsonElement>(text).GetProperty("items").GetArrayLength().ShouldBe(0, route);
            }
            else if (method != "POST" || route != OrganizationEndpoints.CompaniesRoute)
            {
                response.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"{method} {route}: {text}");
            }
        }

        (await intruder.GetFromJsonAsync<OrganizationContextResponse>(OrganizationEndpoints.Route + "/context", Ct))!.Branches.ShouldBeEmpty();
        var role = await AccessTestData.CreateRoleAsync(intruder, "Rol", []);
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(
                intruder, "POST", $"/api/v1/identity/users/{outsider.Id}/roles", new { roleId = role.Id, scopeKind = "branch", scopeId = branch.Id }),
            HttpStatusCode.BadRequest,
            "identity.role.scope_invalid");
        (await ListAsync<BranchResponse>(OrganizationEndpoints.BranchesRoute)).Single().RowVersion.ShouldBe(branch.RowVersion);
    }

    private static IEnumerable<(string Method, string Route, object? Body)> EveryEndpoint(
        Guid company, Guid branch, Guid warehouse, Guid location, Guid series) =>
    [
        ("GET", OrganizationEndpoints.CompaniesRoute, null),
        ("POST", OrganizationEndpoints.CompaniesRoute, Company()),
        ("PUT", $"{OrganizationEndpoints.CompaniesRoute}/{company}", Company(new { rowVersion = 1 })),
        ("GET", OrganizationEndpoints.BranchesRoute, null),
        ("POST", OrganizationEndpoints.BranchesRoute, Branch("X", companyId: company)),
        ("PUT", $"{OrganizationEndpoints.BranchesRoute}/{branch}", Branch("X", rowVersion: 1)),
        ("GET", OrganizationEndpoints.WarehousesRoute, null),
        ("POST", OrganizationEndpoints.WarehousesRoute, Warehouse(branch, "X")),
        ("PUT", $"{OrganizationEndpoints.WarehousesRoute}/{warehouse}", Warehouse(branch, "X")),
        ("GET", LocationsOf(warehouse), null),
        ("POST", LocationsOf(warehouse), new { code = "X", name = "X", isActive = true }),
        ("PUT", LocationRoute(location), new { code = "X", name = "X", isActive = true, rowVersion = 1 }),
        ("GET", NumberingEndpoints.Route, null),
        ("GET", NumberingEndpoints.Route + "/alerts", null),
        ("POST", NumberingEndpoints.Route, Series(branch)),
        ("PUT", $"{NumberingEndpoints.Route}/{series}", Series(branch, version: 1)),
    ];

    private static string LocationsOf(Guid warehouse) => $"{OrganizationEndpoints.WarehousesRoute}/{warehouse}/locations";

    private static string LocationRoute(Guid id) => $"{OrganizationEndpoints.LocationsRoute}/{id}";

    private static Dictionary<string, object?> Company(object? changes = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["legalName"] = "Empresa Uno", ["countryCode"] = "CO", ["baseCurrency"] = "COP", ["isActive"] = true,
        };
        foreach (var property in changes?.GetType().GetProperties() ?? [])
        {
            body[property.Name] = property.GetValue(changes);
        }

        return body;
    }

    private static object Branch(
        string code, string timeZone = "America/Bogota", Guid? companyId = null, uint? rowVersion = null, bool isActive = true,
        string? municipalityCode = null) =>
        new { companyId, code, name = $"Sucursal {code}", municipalityCode, timeZone, isActive, rowVersion };

    private static object Warehouse(Guid branchId, string code, string type = "normal", bool negative = false) =>
        new { branchId, code, name = code, type, allowsNegativeStock = negative, isActive = true, rowVersion = 1 };

    private static object Series(
        Guid branchId, string code = "FV", string prefix = "FV", int from = 1, int to = 100, int? alertPercent = 90, int? version = null) => new
        {
            branchId, documentType = "sales.invoice", code, prefix, rangeFrom = from, rangeTo = to, validFrom = "2026-01-01", isFiscal = true,
            alertPercent, isActive = true, version,
        };

    private static async Task EnableCurrencyAsync(HttpClient client, string code)
    {
        using var response = await AccessTestData.SendAsync(client, "PUT", $"{CurrenciesEndpoints.Route}/{code}", new { rounding = "half_up", isActive = true });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<TestUser> CreateAdministratorAsync(string plan) =>
        await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: plan), administrator: true);

    private Task IssueAsync(Guid series) => _api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
        _admin.TenantId,
        async (services, ct) =>
        {
            await using var connection = await fixture.OpenAppConnectionAsync(_admin.TenantId);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            (await services.GetRequiredService<INumberingService>().NextAsync(series, transaction, ct)).IsSuccess.ShouldBeTrue();
            await transaction.CommitAsync(ct);
        },
        Ct);

    private Task<CompanyResponse> CreateCompanyAsync(object? changes = null) =>
        OkAsync<CompanyResponse>("POST", OrganizationEndpoints.CompaniesRoute, Company(changes), HttpStatusCode.Created);

    private Task<BranchResponse> CreateBranchAsync(Guid company, string code) =>
        OkAsync<BranchResponse>("POST", OrganizationEndpoints.BranchesRoute, Branch(code, companyId: company), HttpStatusCode.Created);

    private Task<WarehouseResponse> CreateWarehouseAsync(Guid branch, string code, string type = "normal", bool negative = false) =>
        OkAsync<WarehouseResponse>("POST", OrganizationEndpoints.WarehousesRoute, Warehouse(branch, code, type, negative), HttpStatusCode.Created);

    private Task<LocationResponse> CreateLocationAsync(Guid warehouse, string code, Guid? parentId = null) =>
        OkAsync<LocationResponse>("POST", LocationsOf(warehouse), new { parentId, code, name = code, isActive = true }, HttpStatusCode.Created);

    private Task<NumberingSeriesResponse> CreateSeriesAsync(object body) =>
        OkAsync<NumberingSeriesResponse>("POST", NumberingEndpoints.Route, body, HttpStatusCode.Created);

    private Task<HttpResponseMessage> SendAsync(string method, string route, object? body = null) =>
        AccessTestData.SendAsync(_client, method, route, body);

    private async Task<T> GetAsync<T>(string route) => (await _client.GetFromJsonAsync<T>(route, Ct))!;

    private async Task<IReadOnlyList<T>> ListAsync<T>(string route, HttpClient? client = null) =>
        (await (client ?? _client).GetFromJsonAsync<CursorPage<T>>(route, Ct))!.Items;

    private async Task<T> OkAsync<T>(string method, string route, object? body = null, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await SendAsync(method, route, body);
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body = null)
    {
        using var response = await SendAsync(method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, $"{method} {route}: {text}");
        return JsonSerializer.Deserialize<JsonElement>(text).GetProperty("code").GetString()!;
    }
}
