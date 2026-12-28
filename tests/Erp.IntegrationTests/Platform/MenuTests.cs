using System.Net;
using System.Net.Http.Json;
using Dapper;
using Erp.BuildingBlocks.Caching;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Platform.Application;
using Erp.Modules.Platform.Contracts.Menu;
using Erp.Modules.Platform.Endpoints;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Platform;

/// <summary>
/// Menú de cada usuario y su organización por el administrador. Se administra en una réplica y se consulta en otra, que ya
/// tiene el menú en la caché.
/// </summary>
public sealed class MenuTests(PostgresFixture fixture, RedisFixture redis) : IAsyncLifetime
{
    private const string Orders = PurchasingTestModule.OrdersItem;
    private const string Products = "catalog.products";

    private PlatformScenario _scenario = null!;
    private TestUser _admin = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => _scenario.Console.ClientFor(_admin);

    public async ValueTask InitializeAsync()
    {
        _scenario = await PlatformScenario.StartAsync(fixture, redis);
        _admin = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true);
    }

    public async ValueTask DisposeAsync() => await _scenario.DisposeAsync();

    [Fact]
    public async Task The_administrator_gets_every_available_item_translated_and_in_order()
    {
        var menu = await GetMenuAsync(_admin);

        menu.Select(i => (i.Code, i.ParentCode, i.Label)).ShouldBe(
        [
            ("platform.general", null, "General"),
            ("platform.home", "platform.general", "Inicio"),
            ("parties.parties", "platform.general", "Terceros"),
            ("localization.fiscal_documents", "platform.general", "Documentos electrónicos"),
            ("localization.fiscal_calendar", "platform.general", "Calendario fiscal"),
            ("localization.legal_reports", "platform.general", "Reportes legales"),
            ("platform.data_transfer", "platform.general", "Importar y exportar"),
            ("catalog.section", null, "Catálogo"),
            (Products, "catalog.section", "Productos"),
            ("catalog.price_lists", "catalog.section", "Listas de precios"),
            ("catalog.units", "catalog.section", "Unidades y categorías"),
            ("sales.section", null, "Ventas"),
            ("sales.pos", "sales.section", "Venta de mostrador"),
            ("sales.quick_invoice", "sales.section", "Factura rápida"),
            ("sales.invoices", "sales.section", "Facturas"),
            ("sales.pos_tickets", "sales.section", "Tiquetes de mostrador"),
            ("sales.credit_notes", "sales.section", "Notas crédito"),
            ("sales.debit_notes", "sales.section", "Notas débito"),
            ("sales.returns", "sales.section", "Devoluciones de clientes"),

            ("sales.orders", "sales.section", "Pedidos"),
            ("sales.quotes", "sales.section", "Cotizaciones"),
            ("sales.approvals", "sales.section", "Aprobaciones de venta"),
            ("sales.commissions", "sales.section", "Comisiones"),
            ("inventory.section", null, "Inventario"),
            ("inventory.stock", "inventory.section", "Existencias"),
            ("inventory.stock_levels", "inventory.section", "Mínimos y máximos"),
            ("inventory.kardex", "inventory.section", "Kardex"),
            ("inventory.adjustments", "inventory.section", "Ajustes"),
            ("inventory.counts", "inventory.section", "Conteos físicos"),
            ("inventory.transfers", "inventory.section", "Transferencias"),
            ("inventory.periods", "inventory.section", "Cierre de periodo"),
            ("platform.administration", null, "Administración"),
            ("identity.users", "platform.administration", "Usuarios"),
            ("identity.roles", "platform.administration", "Roles"),
            ("identity.security", "platform.administration", "Seguridad"),
            ("organization.companies", "platform.administration", "Empresas y sucursales"),
            ("organization.warehouses", "platform.administration", "Almacenes"),
            ("organization.numbering", "platform.administration", "Numeración"),
            ("localization.fiscal_connections", "platform.administration", "Conexión fiscal"),
            ("rules.sets", "platform.administration", "Reglas"),
            ("currencies.settings", "platform.administration", "Monedas"),
            // El plan básico tiene una sola moneda: sin tasas.
            ("platform.parameters", "platform.administration", "Parámetros"),
            ("platform.menu", "platform.administration", "Menú"),
            ("platform.account", null, "Mi cuenta"),
            ("identity.profile", "platform.account", "Mi perfil"),
            ("identity.sessions", "platform.account", "Mis sesiones"),
            ("platform.settings", "platform.account", "Preferencias"),
        ]);
        var products = menu.Single(i => i.Code == Products);
        (products.Route, products.Icon).ShouldBe(("/catalog/products", "package"));
        products.Keywords.ShouldContain("sku");
    }

    [Fact]
    public async Task A_role_without_the_permission_does_not_get_the_item_until_the_role_grants_it()
    {
        var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        var role = await AccessTestData.CreateRoleAsync(Admin, "Consulta usuarios", ["identity.users.read"]);

        var before = await GetCodesAsync(member);
        before.ShouldNotContain("platform.administration");
        before.ShouldNotContain(Products);
        before.ShouldContain("identity.profile");

        await AccessTestData.AssignAsync(Admin, member.Id, role.Id);

        var after = await GetCodesAsync(member);
        after.ShouldContain("identity.users");
        after.ShouldNotContain("identity.roles");
        after.ShouldNotContain(Products);
    }

    [Fact]
    public async Task Changing_the_plan_changes_the_menu_at_once()
    {
        (await GetCodesAsync(_admin)).ShouldNotContain(Orders);

        await ChangePlanAsync("sme");
        var sme = await GetCodesAsync(_admin);
        sme.ShouldContain(Orders);
        sme.ShouldNotContain(PurchasingTestModule.LotsItem, "Su funcionalidad fina es de un plan mayor.");

        await ChangePlanAsync("business");
        (await GetCodesAsync(_admin)).ShouldContain(PurchasingTestModule.LotsItem);

        await ChangePlanAsync("entrepreneur");
        (await GetCodesAsync(_admin)).ShouldNotContain(c => c.StartsWith("purchasing.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_item_behind_a_flag_appears_and_disappears_with_it()
    {
        const string flag = "platform.tenant_usage";
        (await GetCodesAsync(_admin)).ShouldNotContain("platform.usage");

        await DecideAsync(true);
        (await GetCodesAsync(_admin)).ShouldContain("platform.usage");

        await DecideAsync(false);
        (await GetCodesAsync(_admin)).ShouldNotContain("platform.usage");

        Task DecideAsync(bool enabled) => _scenario.OperateAsync(
            "PUT", $"{PlatformConsoleEndpoints.TenantsRoute}/{_admin.TenantId}/flags/{flag}", new { enabled });
    }

    [Fact]
    public async Task The_language_is_the_requested_one_and_otherwise_the_one_in_the_profile()
    {
        (await GetMenuAsync(_admin, "en-US,es;q=0.5")).Single(i => i.Code == Products).Label.ShouldBe("Products");
        (await GetMenuAsync(_admin, "fr-FR")).Single(i => i.Code == Products).Label.ShouldBe("Productos");
        (await GetMenuAsync(_admin, "es;q=0.4, en;q=0.9")).Single(i => i.Code == Products).Label.ShouldBe("Products");
    }

    [Fact]
    public async Task The_administrator_reorders_hides_and_renames_for_everyone_and_can_undo_it()
    {
        var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        (await GetCodesAsync(member)).ShouldBe(
            ["platform.general", "platform.home", "platform.data_transfer", "platform.account", "identity.profile", "identity.sessions", "platform.settings"]);
        var original = await GetSettingsAsync();

        var saved = await SaveAsync(original.Version, Changes(original)
            .OrderByDescending(i => i.Code == "platform.settings")
            .Select(i => i.Code switch
            {
                "identity.sessions" => i with { Hidden = true },
                "identity.profile" => i with { Label = "  Yo  " },
                _ => i,
            }));

        saved.Version.ShouldNotBe(original.Version);
        (await GetMenuAsync(member)).Where(i => i.ParentCode == "platform.account").Select(i => i.Label).ShouldBe(["Preferencias", "Yo"]);
        (await GetMenuAsync(member, "en-US")).Where(i => i.ParentCode == "platform.account").Select(i => i.Label).ShouldBe(["Preferences", "Yo"]);
        var sessions = saved.Items.Single(i => i.Code == "identity.sessions");
        (sessions.Hidden, sessions.DefaultPosition).ShouldBe((true, 1));
        _scenario.Console.Published.Events.OfType<MenuChanged>().Count().ShouldBe(1);

        // Volver a lo declarado no deja rastro en la tabla: los ítems futuros caen en su sitio.
        (await SaveAsync(saved.Version, Changes(original))).Version.ShouldBe(original.Version);
        await using var connection = await fixture.OpenAppConnectionAsync(_admin.TenantId);
        (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM platform.menu_override")).ShouldBe(0);
    }

    [Fact]
    public async Task Saving_the_same_menu_changes_nothing()
    {
        var settings = await GetSettingsAsync();

        (await SaveAsync(settings.Version, Changes(settings))).Version.ShouldBe(settings.Version);

        _scenario.Console.Published.Events.OfType<MenuChanged>().ShouldBeEmpty();
    }

    [Fact]
    public async Task What_the_administrator_changed_is_kept_while_the_module_is_out_of_the_plan()
    {
        await ChangePlanAsync("sme");
        var settings = await GetSettingsAsync();
        await SaveAsync(settings.Version, Changes(settings).Select(i => i.Code == Orders ? i with { Label = "Pedidos" } : i));

        await ChangePlanAsync("entrepreneur");
        var smaller = await GetSettingsAsync();
        smaller.Items.ShouldNotContain(i => i.Code == Orders);
        await SaveAsync(smaller.Version, Changes(smaller).Select(i => i.Code == Products ? i with { Hidden = true } : i));

        await ChangePlanAsync("sme");
        (await GetMenuAsync(_admin)).Single(i => i.Code == Orders).Label.ShouldBe("Pedidos");
    }

    [Fact]
    public async Task A_module_that_returns_to_the_plan_is_where_it_was_although_the_menu_was_reordered_without_it()
    {
        await ChangePlanAsync("sme");
        (await SectionsAsync()).ShouldBe(
            ["platform.general", "catalog.section", "sales.section", "purchasing.section", "receivables.section", "inventory.section", "reports.section", "platform.administration", "platform.account"]);

        await ChangePlanAsync("entrepreneur");
        var smaller = await GetSettingsAsync();
        await SaveAsync(smaller.Version, Changes(smaller)
            .OrderByDescending(i => i.Code is "platform.account").ThenByDescending(i => i.Code is "catalog.section")
            .ThenByDescending(i => i.Code is "inventory.section"));
        (await SectionsAsync()).ShouldBe(
            ["platform.account", "catalog.section", "inventory.section", "platform.general", "sales.section", "platform.administration"]);

        await ChangePlanAsync("sme");
        (await SectionsAsync()).ShouldBe(
            ["platform.account", "catalog.section", "inventory.section", "purchasing.section", "receivables.section", "platform.general", "reports.section", "sales.section", "platform.administration"]);

        async Task<IEnumerable<string>> SectionsAsync() => (await GetMenuAsync(_admin)).Where(i => i.ParentCode is null).Select(i => i.Code);
    }

    [Fact]
    public async Task The_application_can_read_the_declared_items_but_not_change_them()
    {
        await using var connection = new NpgsqlConnection(fixture.CatalogAppConnectionString);
        (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM platform.menu_item")).ShouldBeGreaterThan(0);

        foreach (var statement in new[]
        {
            "INSERT INTO platform.menu_item SELECT * FROM platform.menu_item",
            "UPDATE platform.menu_item SET retired_at = now()",
            "DELETE FROM platform.menu_item",
        })
        {
            (await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync(statement)))
                .SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege, statement);
        }
    }

    [Fact]
    public async Task Two_administrators_saving_at_the_same_time_do_not_overwrite_each_other()
    {
        var settings = await GetSettingsAsync();

        var responses = await Task.WhenAll(Enumerable.Range(1, 5).Select(i => AccessTestData.SendAsync(
            Admin, "PUT", MenuEndpoints.SettingsRoute, Body(settings.Version, Changes(settings).Select(c => c with { Label = $"N{i}" })))));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(4);
    }

    [Fact]
    public async Task Invalid_changes_are_rejected()
    {
        var settings = await GetSettingsAsync();

        await ShouldRejectAsync([new("platform.typo", false, null)], "platform.menu.item_unknown");
        await ShouldRejectAsync([new(Orders, false, null)], "platform.menu.item_unknown");
        await ShouldRejectAsync([new(Products, false, null), new(Products, true, null)], "platform.menu.item_unknown");
        await ShouldRejectAsync([new(Products, false, new string('x', 61))], "platform.menu.label_invalid");
        await ShouldRejectAsync([new("platform.menu", true, null)], "platform.menu.item_required");
        await ShouldRejectAsync([new("platform.administration", true, null)], "platform.menu.item_required");

        await ShouldRejectAsync([null!], "platform.menu.item_unknown");

        async Task ShouldRejectAsync(MenuItemChange[] items, string code) => await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(Admin, "PUT", MenuEndpoints.SettingsRoute, Body(settings.Version, items)), HttpStatusCode.BadRequest, code);
    }

    [Fact]
    public async Task Without_the_permission_the_menu_can_be_neither_organized_nor_seen_as_an_administrator()
    {
        var member = _scenario.Erp.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));

        foreach (var method in new[] { "GET", "PUT" })
        {
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(member, method, MenuEndpoints.SettingsRoute, Body("", [])),
                HttpStatusCode.Forbidden,
                "auth.permission_denied");
        }
    }

    [Fact]
    public async Task Changes_in_one_tenant_are_not_seen_by_another_in_the_same_shard()
    {
        var other = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true);
        var settings = await GetSettingsAsync();

        await SaveAsync(settings.Version, Changes(settings).Select(i => i.Code == Products ? i with { Hidden = true, Label = "Mío" } : i));

        (await GetCodesAsync(_admin)).ShouldNotContain(Products);
        (await GetMenuAsync(other)).Single(i => i.Code == Products).Label.ShouldBe("Productos");
        (await _scenario.Erp.ClientFor(other).GetFromJsonAsync<MenuSettingsResponse>(MenuEndpoints.SettingsRoute, Ct))!
            .Items.ShouldAllBe(i => !i.Hidden && i.Label == null);
    }

    [Fact]
    public async Task Favorites_and_recents_belong_to_each_user()
    {
        var colleague = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId, administrator: true);

        await MarkAsync(_admin, "PUT", "favorites", "identity.users");
        await MarkAsync(_admin, "PUT", "favorites", Products);
        await MarkAsync(_admin, "PUT", "favorites", "identity.users");
        await MarkAsync(_admin, "PUT", "recents", Products);
        await MarkAsync(_admin, "PUT", "recents", "identity.roles");
        await MarkAsync(_admin, "PUT", "recents", Products);
        await MarkAsync(colleague, "PUT", "favorites", "identity.roles");

        var mine = await GetShortcutsAsync(_admin);
        mine.Favorites.ShouldBe(["identity.users", Products]);
        mine.Recents.ShouldBe([Products, "identity.roles"]);
        var theirs = await GetShortcutsAsync(colleague);
        theirs.Favorites.ShouldBe(["identity.roles"]);
        theirs.Recents.ShouldBeEmpty();

        await MarkAsync(_admin, "DELETE", "favorites", "identity.users");
        await MarkAsync(_admin, "DELETE", "favorites", "identity.users");
        (await GetShortcutsAsync(_admin)).Favorites.ShouldBe([Products]);
    }

    [Fact]
    public async Task Favorites_and_recents_are_isolated_between_tenants_in_the_database()
    {
        var other = await fixture.CreateTenantAsync();
        await MarkAsync(_admin, "PUT", "favorites", Products);
        await MarkAsync(_admin, "PUT", "recents", Products);

        foreach (var (tenant, expected) in new[] { (_admin.TenantId, 1L), (other, 0L) })
        {
            await using var connection = await fixture.OpenAppConnectionAsync(tenant);
            (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM platform.menu_favorite")).ShouldBe(expected);
            (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM platform.menu_recent")).ShouldBe(expected);
        }
    }

    [Fact]
    public async Task Only_the_latest_recents_are_kept()
    {
        string[] opened =
        [
            "platform.home", Products, "identity.users", "identity.roles", "identity.security", "platform.parameters",
            "platform.menu", "identity.profile", "identity.sessions", "platform.settings",
        ];
        foreach (var code in opened)
        {
            await MarkAsync(_admin, "PUT", "recents", code);
        }

        (await GetShortcutsAsync(_admin)).Recents.ShouldBe(opened.Reverse().Take(8));
        await using var connection = await fixture.OpenAppConnectionAsync(_admin.TenantId);
        (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM platform.menu_recent")).ShouldBe(8);
    }

    [Fact]
    public async Task Screens_opened_at_the_same_time_in_several_tabs_do_not_exceed_the_limit_of_recents()
    {
        var codes = (await GetMenuAsync(_admin)).Where(i => i.Route is not null).Select(i => i.Code).ToList();
        codes.Count.ShouldBeGreaterThan(8);

        for (var round = 0; round < 20; round++)
        {
            await Task.WhenAll(codes.Select(code => MarkAsync(_admin, "PUT", "recents", code)));
            (await GetShortcutsAsync(_admin)).Recents.Count.ShouldBe(8);
        }
    }

    [Fact]
    public async Task The_database_rejects_rows_of_another_tenant_in_every_menu_table()
    {
        var other = await fixture.CreateTenantAsync();
        await using var connection = await fixture.OpenAppConnectionAsync(_admin.TenantId);
        string[] inserts =
        [
            "menu_override (tenant_id, id, item_code, is_hidden, created_at, created_by) VALUES (@other, @other, 'a.b', true, now(), @other)",
            "menu_favorite (tenant_id, user_id, item_code, added_at, created_at, created_by) VALUES (@other, @other, 'a.b', now(), now(), @other)",
            "menu_recent (tenant_id, user_id, item_code, opened_at, created_at, created_by) VALUES (@other, @other, 'a.b', now(), now(), @other)",
        ];

        foreach (var insert in inserts)
        {
            (await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync("INSERT INTO platform." + insert, new { other })))
                .SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege, insert);
        }
    }

    [Fact]
    public async Task A_role_assigned_in_one_branch_does_not_show_what_administers_the_whole_tenant()
    {
        var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        var role = await AccessTestData.CreateRoleAsync(Admin, "Sucursal", ["platform.menu.manage", "catalog.products.read"]);
        var structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(Admin, member.Id, role.Id, "branch", structure.BranchA);

        var codes = await GetCodesAsync(member);
        codes.ShouldContain(Products);
        codes.ShouldNotContain("platform.menu");
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(_scenario.Erp.ClientFor(member), "GET", MenuEndpoints.SettingsRoute),
            HttpStatusCode.Forbidden,
            "auth.permission_denied");
    }

    [Fact]
    public async Task Organizing_the_menu_is_audited_and_marking_favorites_is_not()
    {
        var settings = await GetSettingsAsync();
        await SaveAsync(settings.Version, Changes(settings).Select(i => i.Code == Products ? i with { Hidden = true } : i));
        await MarkAsync(_admin, "PUT", "favorites", "identity.users");

        await using var connection = await fixture.OpenAppConnectionAsync(_admin.TenantId);
        (await connection.QueryAsync<(string, string)>(
            "SELECT entity_type, action FROM audit.audit_log WHERE entity_type LIKE 'Menu%'")).ShouldBe([("MenuOverride", "created")]);
    }

    [Fact]
    public async Task Without_a_session_there_is_no_menu_nor_shortcuts()
    {
        using var anonymous = _scenario.Erp.CreateClient();
        foreach (var (method, route) in new[]
        {
            ("GET", MenuEndpoints.MyMenuRoute), ("GET", MenuEndpoints.MyMenuRoute + "/shortcuts"),
            ("PUT", $"{MenuEndpoints.MyMenuRoute}/favorites/{Products}"), ("DELETE", $"{MenuEndpoints.MyMenuRoute}/favorites/{Products}"),
            ("PUT", $"{MenuEndpoints.MyMenuRoute}/recents/{Products}"), ("GET", MenuEndpoints.SettingsRoute), ("PUT", MenuEndpoints.SettingsRoute),
        })
        {
            using var response = await AccessTestData.SendAsync(anonymous, method, route);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, $"{method} {route}");
        }
    }

    [Fact]
    public async Task Shortcuts_to_what_the_user_can_no_longer_open_are_not_returned_and_cannot_be_added()
    {
        await ChangePlanAsync("sme");
        await MarkAsync(_admin, "PUT", "favorites", Orders);
        await ChangePlanAsync("entrepreneur");

        (await GetShortcutsAsync(_admin)).Favorites.ShouldBeEmpty();
        foreach (var route in new[] { $"favorites/{Orders}", $"recents/{Orders}", "favorites/platform.general", "recents/platform.typo" })
        {
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(_scenario.Erp.ClientFor(_admin), "PUT", $"{MenuEndpoints.MyMenuRoute}/{route}"),
                HttpStatusCode.NotFound,
                "platform.menu.item_not_found");
        }

        await ChangePlanAsync("sme");
        (await GetShortcutsAsync(_admin)).Favorites.ShouldBe([Orders], "Vuelve con el plan.");
    }

    [Fact]
    public async Task The_worker_discards_the_menu_if_the_api_could_not_do_it()
    {
        await GetMenuAsync(_admin);
        await using (var connection = await fixture.OpenAppConnectionAsync(_admin.TenantId))
        {
            // Como si la Api hubiera caído entre guardar y descartar la caché.
            await connection.ExecuteAsync(
                """
                INSERT INTO platform.menu_override (tenant_id, id, item_code, is_hidden, created_at, created_by)
                VALUES (@tenant, gen_random_uuid(), @item, true, now(), @tenant)
                """,
                new { tenant = _admin.TenantId, item = Products });
        }

        (await GetCodesAsync(_admin)).ShouldContain(Products, "Sigue en la caché.");

        var cache = _scenario.Console.Services.GetRequiredService<ITenantCache>();
        await _scenario.Console.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId,
            async (services, _) =>
            {
                await PlatformEventsHandler.Handle(new MenuChanged(), services.GetRequiredService<ITenantContext>(), cache);
                return true;
            },
            Ct);

        (await GetCodesAsync(_admin)).ShouldNotContain(Products);
    }

    [Fact]
    public async Task Synchronizing_the_declared_items_is_idempotent_and_retires_the_ones_no_longer_declared()
    {
        const string database = "erp_catalog_menu";
        await PostgresFixture.ExecuteAsync(fixture.AdminConnectionString, $"CREATE DATABASE {database}");
        var owner = fixture.ForDatabase(database, owner: true);
        (await fixture.MigrateAsync(owner, new Dictionary<string, string>())).Succeeded.ShouldBeTrue();
        var configuration = ErpServices.Configuration(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = owner,
        });
        await using var connection = new NpgsqlConnection(owner);

        await SynchronizeAsync(withPurchasing: true);
        var all = await CountAsync("retired_at IS NULL");
        await SynchronizeAsync(withPurchasing: true);
        (await CountAsync("updated_at IS NOT NULL")).ShouldBe(0, "Sin cambios no se escribe nada.");

        await SynchronizeAsync(withPurchasing: false);
        (await CountAsync("retired_at IS NOT NULL")).ShouldBe(2);
        (await CountAsync($"code IN ('{PurchasingTestModule.OrdersItem}', '{PurchasingTestModule.LotsItem}') AND retired_at IS NULL")).ShouldBe(0);

        await SynchronizeAsync(withPurchasing: true);
        (await CountAsync("retired_at IS NULL")).ShouldBe(all);

        Task<long> CountAsync(string condition) =>
            connection.ExecuteScalarAsync<long>($"SELECT count(*) FROM platform.menu_item WHERE {condition}")!;

        async Task SynchronizeAsync(bool withPurchasing)
        {
            var services = ErpServices.Application(configuration, fixture.DataProtection);
            if (withPurchasing)
            {
                new PurchasingTestModule().RegisterServices(services, new ConfigurationBuilder().Build());
            }

            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IMenuCatalogSync>().SynchronizeAsync(Ct);
        }
    }

    private static IEnumerable<MenuItemChange> Changes(MenuSettingsResponse settings) =>
        settings.Items.Select(i => new MenuItemChange(i.Code, i.Hidden, i.Label));

    private static object Body(string version, IEnumerable<MenuItemChange> items) => new { version, items = items.ToList() };

    private async Task<IReadOnlyList<MenuItemResponse>> GetMenuAsync(TestUser user, string? language = null)
    {
        var client = _scenario.Erp.ClientFor(user);
        if (language is not null)
        {
            client.DefaultRequestHeaders.Add("Accept-Language", language);
        }

        return (await client.GetFromJsonAsync<MenuResponse>(MenuEndpoints.MyMenuRoute, Ct))!.Items;
    }

    private async Task<IReadOnlyList<string>> GetCodesAsync(TestUser user) => [.. (await GetMenuAsync(user)).Select(i => i.Code)];

    private async Task<MenuShortcutsResponse> GetShortcutsAsync(TestUser user) =>
        (await _scenario.Erp.ClientFor(user).GetFromJsonAsync<MenuShortcutsResponse>(MenuEndpoints.MyMenuRoute + "/shortcuts", Ct))!;

    private async Task MarkAsync(TestUser user, string method, string list, string code)
    {
        using var response = await AccessTestData.SendAsync(
            _scenario.Erp.ClientFor(user), method, $"{MenuEndpoints.MyMenuRoute}/{list}/{code}");
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<MenuSettingsResponse> GetSettingsAsync() =>
        (await Admin.GetFromJsonAsync<MenuSettingsResponse>(MenuEndpoints.SettingsRoute, Ct))!;

    private async Task<MenuSettingsResponse> SaveAsync(string version, IEnumerable<MenuItemChange> items)
    {
        using var response = await AccessTestData.SendAsync(Admin, "PUT", MenuEndpoints.SettingsRoute, Body(version, items));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<MenuSettingsResponse>(Ct))!;
    }

    private Task ChangePlanAsync(string plan) =>
        _scenario.OperateAsync("PUT", $"{PlatformConsoleEndpoints.TenantsRoute}/{_admin.TenantId}/plan", new { plan });

    private sealed record MenuItemChange(string Code, bool Hidden, string? Label);
}
