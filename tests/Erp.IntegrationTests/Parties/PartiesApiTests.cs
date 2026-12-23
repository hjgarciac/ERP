using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Currencies.Endpoints;
using Erp.Modules.Parties;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Endpoints;
using Erp.Modules.Parties.Infrastructure;
using Erp.Modules.Platform.Endpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Parties;

/// <summary>Maestro de terceros con Erp.Api y PostgreSQL reales.</summary>
public sealed class PartiesApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Denied = "auth.permission_denied";
    private const string OutOfScope = "auth.scope_denied";
    private const string Conflict = "concurrency.conflict";
    private const string Taken = "parties.identification.taken";
    private const string Regime = "sample.regime";

    /// <summary>Del paquete de Colombia: admite varios valores a la vez.</summary>
    private const string Several = "co.responsibilities";

    private static readonly Guid Wholesale = Guid.CreateVersion7();

    private readonly FakeCreditUsage _usage = new();
    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture, configure: services =>
        {
            // Lo que aportarán Cartera, listas de precios y los paquetes de país.
            services.AddPartyTaxAttributes(new PartyTaxAttributeDefinition(Regime, "general", "simplified"), new PartyTaxAttributeDefinition("sample.activity"));
            services.AddSingleton<IPartyCreditUsage>(_usage);
            services.AddSingleton<IPriceListDirectory>(new FakePriceLists());
            services.AddSingleton<IMunicipalityDirectory>(new FakeMunicipalities());
        });
        _admin = await CreateAdministratorAsync();
        _client = _api.ClientFor(_admin);
        using var currency = await SendAsync("PUT", $"{CurrenciesEndpoints.Route}/COP", new { rounding = "half_up", isActive = true });
        currency.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task A_party_is_created_completed_and_changed()
    {
        var created = await CreateAsync(Person("1.020.300", "Ana", "Pérez"));
        (created.IdNumber, created.DisplayName, created.CompanyId).ShouldBe(("1020300", "Ana Pérez", null));
        var route = RouteOf(created.Id);
        await OkAsync<PartyContactResponse>("POST", route + "/contacts", Contact("Luis"));
        var address = await OkAsync<PartyAddressResponse>("POST", route + "/addresses", Address("001"));
        address.MunicipalityName.ShouldBe("Municipio de prueba");
        (await CodeAsync("POST", route + "/addresses", HttpStatusCode.BadRequest, Address("999"))).ShouldBe("parties.address.municipality_invalid");
        await OkAsync<PartyRoleResponse>("PUT", route + "/roles/supplier", new { isActive = true, paymentTermDays = 30 });

        var detail = await GetAsync<PartyDetailResponse>(route);
        (detail.Contacts.Single().Name, detail.Addresses.Single().Id, detail.Roles.Single().PaymentTermDays).ShouldBe(("Luis", address.Id, 30));

        var changed = await OkAsync<PartyResponse>("PUT", route, Person("1020300", "Ana", "Gómez", rowVersion: created.RowVersion));
        changed.DisplayName.ShouldBe("Ana Gómez");
        (await CodeAsync("PUT", route, HttpStatusCode.Conflict, Person("1020300", "Eva", "Gómez", rowVersion: created.RowVersion))).ShouldBe(Conflict);
        (await CodeAsync("PUT", route, HttpStatusCode.Conflict, Person("1020300", "Eva", "Gómez"))).ShouldBe(Conflict);

        // El mismo tercero es cliente y proveedor: un solo registro.
        await OkAsync<PartyRoleResponse>("PUT", route + "/roles/customer", new { isActive = true });
        (await SearchAsync(string.Empty)).Single().Roles.ShouldBe(["customer", "supplier"]);
    }

    [Fact]
    public async Task Only_one_contact_and_one_address_are_the_main_ones()
    {
        var route = RouteOf((await CreateAsync(Person("1", "Ana", "Pérez"))).Id);
        var first = await OkAsync<PartyContactResponse>("POST", route + "/contacts", Contact("Luis", primary: true));
        await OkAsync<PartyContactResponse>("POST", route + "/contacts", Contact("Marta", primary: true));
        var home = await OkAsync<PartyAddressResponse>("POST", route + "/addresses", Address(primary: true));
        await OkAsync<PartyAddressResponse>("POST", route + "/addresses", Address(primary: true));

        var detail = await GetAsync<PartyDetailResponse>(route);
        detail.Contacts.Single(c => c.IsPrimary).Name.ShouldBe("Marta");
        detail.Addresses.Single(a => a.IsPrimary).Id.ShouldNotBe(home.Id);

        // Quien tenía abierto el primero no pisa el cambio sin verlo.
        (await CodeAsync("PUT", $"{route}/contacts/{first.Id}", HttpStatusCode.Conflict, Contact("Luis", rowVersion: first.RowVersion))).ShouldBe(Conflict);
    }

    [Fact]
    public async Task A_duplicated_identification_is_rejected_however_it_is_written()
    {
        await CreateAsync(Organization("900.123.456", "Comercial Uno"));
        var other = await CreateAsync(Organization("900999", "Comercial Dos"));

        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.Conflict, Organization("900 123 456", "Otra"))).ShouldBe(Taken);
        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.Conflict, Organization("900-123-456", "Otra", digit: "7"))).ShouldBe(Taken);
        (await CodeAsync("PUT", RouteOf(other.Id), HttpStatusCode.Conflict, Organization("900123456", "Comercial Dos", rowVersion: other.RowVersion)))
            .ShouldBe(Taken);
        (await GetAsync<PartyDetailResponse>(RouteOf(other.Id))).Party.IdNumber.ShouldBe("900999");

        // El mismo número con otro tipo es otra identificación.
        await CreateAsync(Organization("900123456", "Comercial Tres", idType: "other"));
    }

    [Fact]
    public async Task A_country_identification_is_validated_by_its_package()
    {
        // El paquete de Colombia calcula el dígito de verificación cuando no se escribe...
        var nit = await CreateAsync(Organization("800.197.268", "Con dígito calculado", idType: "co_nit"));
        (nit.IdNumber, nit.IdCheckDigit).ShouldBe(("800197268", "4"));

        // ...lo rechaza si no coincide y no admite letras donde el número solo lleva dígitos.
        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.BadRequest, Organization("890900608", "X", digit: "0", idType: "co_nit")))
            .ShouldBe("parties.identification.check_digit_invalid");
        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.BadRequest, Organization("80A197268", "X", idType: "co_nit")))
            .ShouldBe("parties.identification.number_invalid");

        // Una cédula de ciudadanía es solo de personas naturales.
        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.BadRequest, Organization("1020304050", "X", idType: "co_cc")))
            .ShouldBe("parties.identification.type_invalid");
    }

    [Fact]
    public async Task Simultaneous_creations_with_the_same_identification_leave_only_one()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            SendAsync("POST", PartiesEndpoints.Route, Organization("777", $"Uno {i}"))));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(5);
    }

    [Fact]
    public async Task By_company_each_one_has_its_own_parties_but_not_the_common_ones_again()
    {
        var one = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        var two = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        var common = await CreateAsync(Organization("1", "Común"));
        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.BadRequest, Organization("2", "X", one.Company)))
            .ShouldBe("parties.party.company_not_allowed");

        await SetPerCompanyAsync();

        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.BadRequest, Organization("2", "X"))).ShouldBe("parties.party.company_required");
        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.BadRequest, Organization("2", "X", Guid.NewGuid())))
            .ShouldBe("parties.party.company_not_found");
        var ofOne = await CreateAsync(Organization("2", "De uno", one.Company));
        var ofTwo = await CreateAsync(Organization("2", "De dos", two.Company));
        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.Conflict, Organization("2", "X", one.Company))).ShouldBe(Taken);
        (await CodeAsync("POST", PartiesEndpoints.Route, HttpStatusCode.Conflict, Organization("1", "X", one.Company))).ShouldBe(Taken);

        // Un tercero común chocaría con el de cada empresa.
        (await CodeAsync("PUT", RouteOf(common.Id), HttpStatusCode.Conflict, Organization("2", "Común", rowVersion: common.RowVersion))).ShouldBe(Taken);

        (await SearchAsync($"companyId={one.Company}")).Select(p => p.Id).ShouldBe([common.Id, ofOne.Id], ignoreOrder: true);
        (await SearchAsync($"companyId={two.Company}")).Select(p => p.Id).ShouldBe([common.Id, ofTwo.Id], ignoreOrder: true);
    }

    [Theory]
    [InlineData("perez")]
    [InlineData("PÉREZ")]
    [InlineData("gomez maria")]
    [InlineData("nandu")]
    [InlineData("ñan")]
    [InlineData("1.020-30")]
    public async Task The_search_tolerates_accents_case_order_and_separators(string text)
    {
        var ana = await CreateAsync(new
        {
            kind = "person", idType = "national_id", idNumber = "1020300", firstName = "María", lastName = "Pérez", secondLastName = "Gómez",
            tradeName = "Ñandú", isActive = true,
        });
        await CreateAsync(Person("555", "Luis", "Rojas"));

        (await SearchAsync($"search={Uri.EscapeDataString(text)}")).Select(p => p.Id).ShouldBe([ana.Id]);
    }

    [Fact]
    public async Task The_list_filters_and_pages_by_name_without_wildcards()
    {
        var ana = await CreateAsync(Person("1", "Ana", "Uno"));
        var eva = await CreateAsync(Person("2", "Eva", "Dos", isActive: false));
        var luis = await CreateAsync(Person("3", "Luis", "Tres"));
        await OkAsync<PartyRoleResponse>("PUT", RouteOf(luis.Id) + "/roles/carrier", new { isActive = true });
        await OkAsync<PartyRoleResponse>("PUT", RouteOf(ana.Id) + "/roles/carrier", new { isActive = false });

        (await SearchAsync("role=carrier")).Select(p => p.Id).ShouldBe([luis.Id], "Un rol inactivo ya no cuenta.");
        (await SearchAsync("isActive=false")).Select(p => p.Id).ShouldBe([eva.Id]);
        (await SearchAsync("search=%25")).ShouldBeEmpty();
        (await SearchAsync("search=_")).ShouldBeEmpty();
        (await CodeAsync("GET", PartiesEndpoints.Route + "?role=boss", HttpStatusCode.BadRequest)).ShouldBe("parties.role.unknown");
        (await SendAsync("GET", PartiesEndpoints.Route + "?search=" + new string('a', 101))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var first = await GetAsync<CursorPage<PartyListItemResponse>>(PartiesEndpoints.Route + "?limit=2");
        first.Items.Select(p => p.Id).ShouldBe([ana.Id, eva.Id]);
        var second = await GetAsync<CursorPage<PartyListItemResponse>>($"{PartiesEndpoints.Route}?limit=2&cursor={Uri.EscapeDataString(first.NextCursor!)}");
        (second.Items.Single().Id, second.NextCursor).ShouldBe((luis.Id, null));
    }

    [Fact]
    public async Task The_tax_attribute_read_at_a_date_is_the_one_in_force()
    {
        var party = await CreateAsync(Organization("900", "Comercial Uno"));
        var route = RouteOf(party.Id) + "/tax-attributes";
        var general = await OkAsync<PartyTaxAttributeResponse>("POST", route, Attribute("general", "2025-01-01"));
        var simplified = await OkAsync<PartyTaxAttributeResponse>("POST", route, Attribute("simplified", "2026-07-01"));

        async Task<string[]> OnAsync(string date) =>
            [.. (await GetAsync<PartyTaxAttributesResponse>($"{route}?on={date}")).Items.Select(a => a.Value)];
        (await OnAsync("2024-12-31")).ShouldBeEmpty();
        (await OnAsync("2025-01-01")).ShouldBe(["general"]);
        (await OnAsync("2026-06-30")).ShouldBe(["general"]);
        (await OnAsync("2026-07-01")).ShouldBe(["simplified"]);

        // Lo mismo para los demás módulos, con el Id que guardará el documento.
        (await ApiAsync((api, ct) => api.GetTaxAttributesAsync(party.Id, new DateOnly(2026, 6, 30), ct))).Single()
            .ShouldBe(new PartyTaxAttributeValue(general.Id, Regime, "general", new DateOnly(2025, 1, 1), new DateOnly(2026, 6, 30)));

        (await CodeAsync("POST", route, HttpStatusCode.Conflict, Attribute("general", "2026-01-01", "2026-02-01")))
            .ShouldBe("parties.tax_attribute.validity_overlap");
        (await CodeAsync("POST", route, HttpStatusCode.BadRequest, Attribute("typo", "2027-01-01"))).ShouldBe("parties.tax_attribute.value_invalid");
        (await CodeAsync("POST", route, HttpStatusCode.BadRequest, Attribute("general", "2027-01-01", key: "sample.typo")))
            .ShouldBe("parties.tax_attribute.key_unknown");

        using var voided = await SendAsync("DELETE", $"{route}/{simplified.Id}");
        voided.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await OnAsync("2026-07-01")).ShouldBeEmpty();
        var history = (await GetAsync<PartyTaxAttributesResponse>(route)).Items;
        history.Select(a => (a.Value, a.IsVoided)).ShouldBe([("simplified", true), ("general", false)]);

        // Anulado el siguiente, el anterior puede volver a quedar sin fin.
        string? noEnd = null;
        var body = new { validTo = noEnd, rowVersion = history[1].RowVersion };
        (await OkAsync<PartyTaxAttributeResponse>("PUT", $"{route}/{general.Id}", body)).ValidTo.ShouldBeNull();
        (await CodeAsync("PUT", $"{route}/{general.Id}", HttpStatusCode.Conflict, body)).ShouldBe(Conflict);
    }

    [Fact]
    public async Task An_attribute_that_admits_several_values_keeps_them_all_in_force()
    {
        var party = await CreateAsync(Organization("900", "Comercial Uno"));
        var route = RouteOf(party.Id) + "/tax-attributes";
        async Task<string[]> OnAsync(string date) =>
            [.. (await GetAsync<PartyTaxAttributesResponse>($"{route}?on={date}")).Items.Select(a => a.Value).Order(StringComparer.Ordinal)];

        // El mismo día: ninguno cierra al otro ni choca con él.
        var first = await OkAsync<PartyTaxAttributeResponse>("POST", route, Attribute("example_a", "2026-01-01", key: Several));
        await OkAsync<PartyTaxAttributeResponse>("POST", route, Attribute("example_b", "2026-01-01", key: Several));
        (await OnAsync("2026-01-01")).ShouldBe(["example_a", "example_b"]);

        // Cada uno termina por su cuenta, y repetir el mismo valor en las mismas fechas sí es un error.
        (await OkAsync<PartyTaxAttributeResponse>("PUT", $"{route}/{first.Id}", new { validTo = "2026-06-30", rowVersion = first.RowVersion }))
            .ValidTo.ShouldBe(new DateOnly(2026, 6, 30));
        (await OnAsync("2026-07-01")).ShouldBe(["example_b"]);
        (await CodeAsync("POST", route, HttpStatusCode.Conflict, Attribute("example_a", "2026-06-30", key: Several)))
            .ShouldBe("parties.tax_attribute.validity_overlap");
        (await CodeAsync("POST", route, HttpStatusCode.BadRequest, Attribute("typo", "2026-01-01", key: Several)))
            .ShouldBe("parties.tax_attribute.value_invalid");

        (await GetAsync<PartyOptionsResponse>($"{PartiesEndpoints.Route}/options")).TaxAttributes.Where(a => a.Multiple).Select(a => a.Key)
            .ShouldBe([Several]);
    }

    [Fact]
    public void Migrations_are_in_sync_with_the_model()
    {
        using var scope = fixture.CreateScope(tenantId: null);

        scope.ServiceProvider.GetRequiredService<PartiesDbContext>().Database.HasPendingModelChanges()
            .ShouldBeFalse("Falta generar una migración para cambios del modelo.");
    }

    [Fact]
    public async Task Simultaneous_tax_values_never_overlap()
    {
        var route = RouteOf((await CreateAsync(Organization("900", "Comercial Uno"))).Id) + "/tax-attributes";

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SendAsync("POST", route, Attribute("general", "2026-01-01"))));

        responses.Count(r => r.IsSuccessStatusCode).ShouldBe(1);
        (await GetAsync<PartyTaxAttributesResponse>(route)).Items.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Other_modules_get_the_names_of_several_parties_in_one_call_and_only_from_their_tenant()
    {
        var ana = await CreateAsync(Person("1020300", "Ana", "Pérez"));
        var shop = await CreateAsync(Organization("900", "Comercial Uno"));
        var ids = new[] { ana.Id, shop.Id, Guid.CreateVersion7() };

        var names = await ApiAsync((api, ct) => api.GetNamesAsync(ids, ct));

        names.Keys.ShouldBe([ana.Id, shop.Id], ignoreOrder: true, "El que no existe no viene.");
        (names[ana.Id].DisplayName, names[ana.Id].Identification.Number).ShouldBe(("Ana Pérez", "1020300"));
        names[shop.Id].DisplayName.ShouldBe("Comercial Uno");
        (await ApiAsync((api, ct) => api.GetNamesAsync([], ct))).ShouldBeEmpty();

        var other = await fixture.CreateTenantAsync(plan: "sme");
        (await _api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            other, (services, ct) => services.GetRequiredService<IPartiesApi>().GetNamesAsync(ids, ct), Ct)).ShouldBeEmpty("Otro tenant no los ve.");
    }

    [Fact]
    public async Task The_available_credit_is_the_limit_minus_what_the_customer_owes()
    {
        var party = await CreateAsync(Person("1", "Ana", "Pérez"));
        var seller = await CreateAsync(Person("2", "Luis", "Rojas"));
        var route = RouteOf(party.Id) + "/roles/customer";

        (await CodeAsync("PUT", route, HttpStatusCode.BadRequest, Customer(salespersonId: seller.Id))).ShouldBe("parties.role.salesperson_invalid");
        (await CodeAsync("PUT", route, HttpStatusCode.BadRequest, Customer(100, "USD"))).ShouldBe("parties.role.currency_not_enabled");
        (await CodeAsync("PUT", route, HttpStatusCode.BadRequest, Customer(priceListId: Guid.NewGuid()))).ShouldBe("parties.role.price_list_not_found");
        (await ApiAsync((api, ct) => api.GetCreditAsync(party.Id, ct))).ShouldBeNull();

        await OkAsync<PartyRoleResponse>("PUT", RouteOf(seller.Id) + "/roles/salesperson", new { isActive = true });
        _usage.Used = 1_200.5m;
        var role = await OkAsync<PartyRoleResponse>("PUT", route, Customer(1000, "COP", seller.Id, Wholesale));
        (role.CreditUsed, role.CreditAvailable, role.SalespersonName).ShouldBe((1200.5m, -200.5m, "Luis Rojas"));
        _usage.Used = 400m;
        (await GetAsync<PartyDetailResponse>(RouteOf(party.Id))).Roles.Single().CreditAvailable.ShouldBe(600m);
        (await ApiAsync((api, ct) => api.GetCreditAsync(party.Id, ct))).ShouldBe(new PartyCredit(1000m, "COP", 400m));

        // Vende y edita clientes, pero no decide cuánto se les fía.
        using var client = await MemberAsync(null, null, PartiesPermissions.Read, PartiesPermissions.Manage);
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(client, "PUT", route, Customer(9999, "COP", seller.Id, Wholesale, role.RowVersion)),
            HttpStatusCode.Forbidden,
            Denied);
        using var same = await AccessTestData.SendAsync(client, "PUT", route, Customer(1000, "COP", null, Wholesale, role.RowVersion));
        same.StatusCode.ShouldBe(HttpStatusCode.OK, "Con el mismo límite puede cambiar lo demás.");
    }

    [Fact]
    public async Task The_largest_credit_limit_travels_as_text_and_comes_back_without_losing_a_decimal()
    {
        const string limit = "999999999999999.9999";
        _usage.Used = 0.0001m;
        var route = RouteOf((await CreateAsync(Person("1", "Ana", "Pérez"))).Id);
        await OkAsync<PartyRoleResponse>("PUT", route + "/roles/customer", Customer(decimal.Parse(limit, CultureInfo.InvariantCulture), "COP"));

        var role = (await GetAsync<JsonElement>(route)).GetProperty("roles")[0];

        // Como número JSON, el navegador lo leería 1000000000000000 y lo guardaría así al editar cualquier otro dato del rol.
        role.GetProperty("creditLimit").ValueKind.ShouldBe(JsonValueKind.String);
        role.GetProperty("creditLimit").GetString().ShouldBe(limit);
        role.GetProperty("creditUsed").GetString().ShouldBe("0.0001");
        role.GetProperty("creditAvailable").GetString().ShouldBe("999999999999999.9998");

        // Quien no decide el crédito puede devolverlo tal como lo leyó y cambiar lo demás.
        using var client = await MemberAsync(null, null, PartiesPermissions.Read, PartiesPermissions.Manage);
        using var same = await AccessTestData.SendAsync(client, "PUT", route + "/roles/customer", new
        {
            isActive = true,
            paymentTermDays = 60,
            creditLimit = role.GetProperty("creditLimit"),
            creditCurrency = "COP",
            rowVersion = role.GetProperty("rowVersion"),
        });
        same.StatusCode.ShouldBe(HttpStatusCode.OK, await same.Content.ReadAsStringAsync(Ct));
        (await GetAsync<PartyDetailResponse>(route)).Roles.Single().CreditLimit.ShouldBe(999_999_999_999_999.9999m);
    }

    [Fact]
    public async Task A_role_in_a_branch_reaches_the_parties_of_its_company_and_the_common_ones()
    {
        var one = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        var two = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        var common = await CreateAsync(Organization("1", "Común"));
        await SetPerCompanyAsync();
        var mine = await CreateAsync(Organization("2", "De uno", one.Company));
        var foreign = await CreateAsync(Organization("2", "De dos", two.Company));
        using var client = await MemberAsync(
            "branch", one.BranchA, PartiesPermissions.Read, PartiesPermissions.Manage, PartiesPermissions.TaxAttributesManage);

        (await client.GetFromJsonAsync<CursorPage<PartyListItemResponse>>(PartiesEndpoints.Route, Ct))!.Items.Select(p => p.Id)
            .ShouldBe([common.Id, mine.Id], ignoreOrder: true);
        (await client.GetAsync(RouteOf(mine.Id), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AccessTestData.SendAsync(client, "POST", PartiesEndpoints.Route, Organization("3", "Nuevo", one.Company)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        foreach (var (method, route, body) in OfOneParty(foreign.Id, Guid.NewGuid())
                     .Append(("POST", PartiesEndpoints.Route, Organization("4", "X", two.Company))))
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(client, method, route, body), HttpStatusCode.Forbidden, OutOfScope);
        }
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read_nor_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));

        foreach (var (method, route, body) in EveryEndpoint(Guid.NewGuid(), Guid.NewGuid()))
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(member, method, route, body), HttpStatusCode.Forbidden, Denied);
        }

        // Leer no es escribir, y editar un tercero no es tocar lo fiscal.
        using var reader = await MemberAsync(null, null, PartiesPermissions.Read);
        foreach (var (method, route, body) in EveryEndpoint(Guid.NewGuid(), Guid.NewGuid()).Where(e => e.Method != "GET"))
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(reader, method, route, body), HttpStatusCode.Forbidden, Denied);
        }

        using var editor = await MemberAsync(null, null, PartiesPermissions.Read, PartiesPermissions.Manage);
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(editor, "POST", RouteOf(Guid.NewGuid()) + "/tax-attributes", Attribute("general", "2026-01-01")),
            HttpStatusCode.Forbidden,
            Denied);
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_changes_anything()
    {
        var party = await CreateAsync(Organization("900", "Comercial Uno"));
        var contact = await OkAsync<PartyContactResponse>("POST", RouteOf(party.Id) + "/contacts", Contact("Luis"));
        var attribute = await OkAsync<PartyTaxAttributeResponse>("POST", RouteOf(party.Id) + "/tax-attributes", Attribute("general", "2026-01-01"));
        using var intruder = _api.ClientFor(await CreateAdministratorAsync());

        foreach (var child in new[] { contact.Id, attribute.Id })
        {
            foreach (var (method, route, body) in OfOneParty(party.Id, child))
            {
                await AccessTestData.ShouldFailAsync(
                    await AccessTestData.SendAsync(intruder, method, route, body), HttpStatusCode.NotFound, "parties.party.not_found");
            }
        }

        (await intruder.GetFromJsonAsync<CursorPage<PartyListItemResponse>>(PartiesEndpoints.Route + "?search=comercial", Ct))!.Items.ShouldBeEmpty();

        // La misma identificación está libre en el otro tenant, y no puede enlazar un vendedor ajeno.
        using var created = await AccessTestData.SendAsync(intruder, "POST", PartiesEndpoints.Route, Organization("900", "Otra"));
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var own = (await created.Content.ReadFromJsonAsync<PartyResponse>(Ct))!;
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(intruder, "PUT", RouteOf(own.Id) + "/roles/customer", Customer(salespersonId: party.Id)),
            HttpStatusCode.BadRequest,
            "parties.role.salesperson_invalid");
        (await GetAsync<PartyDetailResponse>(RouteOf(party.Id))).Party.RowVersion.ShouldBe(party.RowVersion);
    }

    [Fact]
    public async Task The_database_itself_hides_the_rows_of_other_tenants()
    {
        var route = RouteOf((await CreateAsync(Organization("900", "Comercial Uno"))).Id);
        await OkAsync<PartyContactResponse>("POST", route + "/contacts", Contact("Luis"));
        await OkAsync<PartyAddressResponse>("POST", route + "/addresses", Address());
        await OkAsync<PartyRoleResponse>("PUT", route + "/roles/supplier", new { isActive = true });
        await OkAsync<PartyTaxAttributeResponse>("POST", route + "/tax-attributes", Attribute("general", "2026-01-01"));
        var other = await fixture.CreateTenantAsync(plan: "sme");

        foreach (var table in new[] { "party", "party_role", "party_contact", "party_address", "party_tax_attribute" })
        {
            (await CountAsync(_admin.TenantId, table)).ShouldBe(1, table);
            (await CountAsync(other, table)).ShouldBe(0, table);
        }
    }

    [Fact]
    public async Task The_search_index_is_a_trigram_index_that_starts_by_the_tenant()
    {
        await using var connection = await fixture.OpenOwnerConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT indexdef FROM pg_indexes WHERE schemaname = 'parties' AND indexname = 'ix_party_search'", connection);

        var definition = ((string?)await command.ExecuteScalarAsync(Ct)).ShouldNotBeNull();
        definition.ShouldContain("USING gin (tenant_id");
        definition.ShouldContain("gin_trgm_ops");
    }

    [Fact]
    public async Task The_options_are_translated_to_the_language_of_the_request()
    {
        async Task<PartyOptionsResponse> InAsync(string language)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, PartiesEndpoints.Route + "/options");
            request.Headers.AcceptLanguage.ParseAdd(language);
            using var response = await _client.SendAsync(request, Ct);
            return (await response.Content.ReadFromJsonAsync<PartyOptionsResponse>(Ct))!;
        }

        var (spanish, english) = (await InAsync("es-CO"), await InAsync("en-US"));
        (spanish.PerCompany, spanish.Currencies.Single(), spanish.PriceLists.Single().Name).ShouldBe((false, "COP", "Mayorista"));
        spanish.IdTypes.Where(t => t.Country is null).Select(t => t.Code).ShouldBe(["tax_id", "national_id", "passport", "other"]);
        // Los del paquete de Colombia, que el host descubre por convención.
        spanish.IdTypes.Single(t => t.Code == "co_cc").ShouldSatisfyAllConditions(
            t => t.Name.ShouldBe("Cédula de ciudadanía"), t => t.Country.ShouldBe("CO"), t => t.Kinds.ShouldBe(["person"]), t => t.DigitsOnly.ShouldBeTrue());
        spanish.IdTypes.Where(t => t.DigitsOnly).Select(t => t.Code).ShouldBe(["co_cc", "co_nit", "co_ti", "co_rc"], ignoreOrder: true);
        english.IdTypes.Single(t => t.Code == "co_cc").Name.ShouldBe("Citizenship card");
        spanish.TaxAttributes.Single(a => a.Key == Regime).Options.Count.ShouldBe(2);
        spanish.IdTypes.Single(t => t.Code == "passport").Name.ShouldBe("Pasaporte");
        english.IdTypes.Single(t => t.Code == "passport").Name.ShouldBe("Passport");
    }

    private static IEnumerable<(string Method, string Route, object? Body)> EveryEndpoint(Guid party, Guid child) =>
    [
        ("GET", PartiesEndpoints.Route, null),
        ("GET", PartiesEndpoints.Route + "/options", null),
        ("POST", PartiesEndpoints.Route, Organization("1", "X")),
        .. OfOneParty(party, child),
    ];

    private static IEnumerable<(string Method, string Route, object? Body)> OfOneParty(Guid party, Guid child)
    {
        var route = RouteOf(party);
        return
        [
            ("GET", route, null),
            ("PUT", route, Organization("1", "X", rowVersion: 1)),
            ("PUT", route + "/roles/customer", Customer(rowVersion: 1)),
            ("POST", route + "/contacts", Contact("X")),
            ("PUT", $"{route}/contacts/{child}", Contact("X", rowVersion: 1)),
            ("POST", route + "/addresses", Address()),
            ("PUT", $"{route}/addresses/{child}", Address(rowVersion: 1)),
            ("GET", route + "/tax-attributes", null),
            ("POST", route + "/tax-attributes", Attribute("general", "2026-01-01")),
            ("PUT", $"{route}/tax-attributes/{child}", new { validTo = "2026-12-31", rowVersion = 1 }),
            ("DELETE", $"{route}/tax-attributes/{child}", null),
        ];
    }

    private static string RouteOf(Guid party) => $"{PartiesEndpoints.Route}/{party}";

    private static object Person(string number, string first, string last, uint? rowVersion = null, bool isActive = true) =>
        new { kind = "person", idType = "national_id", idNumber = number, firstName = first, lastName = last, isActive, rowVersion };

    private static object Organization(
        string number, string name, Guid? companyId = null, string? digit = null, string idType = "tax_id", uint? rowVersion = null) =>
        new { companyId, kind = "organization", idType, idNumber = number, idCheckDigit = digit, legalName = name, isActive = true, rowVersion };

    private static object Customer(
        decimal? creditLimit = null, string? creditCurrency = null, Guid? salespersonId = null, Guid? priceListId = null, uint? rowVersion = null) =>
        new { isActive = true, paymentTermDays = 30, creditLimit, creditCurrency, salespersonId, priceListId, rowVersion };

    private static object Contact(string name, bool primary = false, uint? rowVersion = null) =>
        new { name, email = "contacto@example.test", isPrimary = primary, isActive = true, rowVersion };

    private static object Address(string? municipalityCode = null, bool primary = false, uint? rowVersion = null) =>
        new { name = "Principal", line = "Calle 1 # 2-3", countryCode = "CO", municipalityCode, isPrimary = primary, isActive = true, rowVersion };

    private static object Attribute(string value, string from, string? to = null, string key = Regime) =>
        new { key, value, validFrom = from, validTo = to };

    private async Task SetPerCompanyAsync()
    {
        using var response = await SendAsync(
            "PUT", $"{TenantSettingsEndpoints.ParametersRoute}/parties.identification.uniqueness", new { value = "company" });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<TestUser> CreateAdministratorAsync() =>
        await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);

    private async Task<HttpClient> MemberAsync(string? scopeKind, Guid? scopeId, params string[] permissions)
    {
        var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        var role = await AccessTestData.CreateRoleAsync(_client, $"Rol {Guid.NewGuid():N}", permissions);
        await AccessTestData.AssignAsync(_client, member.Id, role.Id, scopeKind, scopeId);
        return _api.ClientFor(member);
    }

    private Task<T> ApiAsync<T>(Func<IPartiesApi, CancellationToken, Task<T>> call) =>
        _api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId, (services, ct) => call(services.GetRequiredService<IPartiesApi>(), ct), Ct);

    private async Task<long> CountAsync(Guid tenantId, string table)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM parties.{table}", connection);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private Task<PartyResponse> CreateAsync(object body) => OkAsync<PartyResponse>("POST", PartiesEndpoints.Route, body, HttpStatusCode.Created);

    private async Task<IReadOnlyList<PartyListItemResponse>> SearchAsync(string query) =>
        (await GetAsync<CursorPage<PartyListItemResponse>>($"{PartiesEndpoints.Route}?{query}")).Items;

    private Task<HttpResponseMessage> SendAsync(string method, string route, object? body = null) =>
        AccessTestData.SendAsync(_client, method, route, body);

    private async Task<T> GetAsync<T>(string route) => (await _client.GetFromJsonAsync<T>(route, Ct))!;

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

    private sealed class FakeCreditUsage : IPartyCreditUsage
    {
        public decimal Used { get; set; }

        public Task<decimal> GetUsedAsync(Guid partyId, string currency, CancellationToken cancellationToken) => Task.FromResult(Used);
    }

    private sealed class FakePriceLists : IPriceListDirectory
    {
        public Task<IReadOnlyList<PriceListRef>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PriceListRef>>([new PriceListRef(Wholesale, "Mayorista")]);
    }

    private sealed class FakeMunicipalities : IMunicipalityDirectory
    {
        public string Country => "CO";

        public string? FindName(string code) => code == "001" ? "Municipio de prueba" : null;
    }
}
