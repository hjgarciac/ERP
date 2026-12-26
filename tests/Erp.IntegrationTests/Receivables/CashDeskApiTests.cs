using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Receivables;
using Erp.Modules.Receivables.Endpoints;
using Npgsql;

namespace Erp.IntegrationTests.Receivables;

/// <summary>Cajas, apertura de turnos y movimientos de efectivo (ADR-0033) con Erp.Api sobre PostgreSQL.</summary>
public sealed class CashDeskApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Registers = CashEndpoints.RegistersRoute;
    private const string Sessions = CashEndpoints.SessionsRoute;

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private TestStructure _structure = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        foreach (var currency in new[] { "COP", "USD" })
        {
            using var enabled = await AccessTestData.SendAsync(_client, "PUT", $"/api/v1/currencies/{currency}", new { rounding = "half_up", isActive = true });
            enabled.IsSuccessStatusCode.ShouldBeTrue(await enabled.Content.ReadAsStringAsync(Ct));
        }

        using var rate = await AccessTestData.SendAsync(_client, "POST", "/api/v1/currencies/rates", new
        {
            from = "USD", to = "COP", rateType = "official", valueDate = DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd", null), valueTime = "00:00:00", rate = "4000",
        });
        rate.IsSuccessStatusCode.ShouldBeTrue(await rate.Content.ReadAsStringAsync(Ct));
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Several_cashiers_of_a_branch_work_at_the_same_time_each_with_their_own_register()
    {
        var (first, second) = (await RegisterAsync("C1"), await RegisterAsync("C2"));
        using var ana = await UserAsync(DefaultRoles.Cashier);
        using var luis = await UserAsync(DefaultRoles.Cashier);

        var opened = await Task.WhenAll(OpenAsync(ana, first.Id, new { amount = "200000" }, new { currency = "usd", amount = "50.25" }), OpenAsync(luis, second.Id));

        opened[0].Session.CashierId.ShouldNotBe(opened[1].Session.CashierId);
        (opened[0].Session.RegisterCode, opened[0].Session.Status).ShouldBe(("C1", "open"));
        opened[0].Session.CashierName.ShouldNotBeNullOrEmpty();
        opened[0].Movements.Select(m => (m.Kind, m.Currency, m.Amount)).ShouldBe([("opening", "COP", 200000m), ("opening", "USD", 50.25m)]);
        opened[1].Movements.ShouldBeEmpty("Se puede abrir sin base.");
        (await GetAsync<CashSessionResponse>($"{Sessions}/current", ana)).Session.Id.ShouldBe(opened[0].Session.Id);
        (await GetAsync<CashSessionResponse>($"{Sessions}/current", luis)).Session.Id.ShouldBe(opened[1].Session.Id);
        (await GetAsync<CursorPage<CashRegisterResponse>>(Registers, ana)).Items.Select(r => (r.Code, r.InUse)).ShouldBe([("C1", true), ("C2", true)]);
    }

    [Theory]
    [InlineData(DefaultRoles.Cashier, new[] { "receivables.my_cash" })]
    [InlineData(DefaultRoles.Accountant, new[] { "receivables.cash_sessions" })]
    [InlineData(DefaultRoles.Seller, new string[0])]
    public async Task The_menu_offers_each_role_only_its_cash_screens(string role, string[] expected)
    {
        using var client = await UserAsync(role);

        using var menu = JsonDocument.Parse(await client.GetStringAsync("/api/v1/me/menu", Ct));

        menu.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("code").GetString()!)
            .Where(c => c.Contains("cash", StringComparison.Ordinal)).ShouldBe(expected);
    }

    [Fact]
    public async Task Two_cashiers_opening_the_same_register_at_once_only_one_gets_it()
    {
        var register = await RegisterAsync("C1");
        var cashiers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => UserAsync(DefaultRoles.Cashier)));

        var codes = await Task.WhenAll(cashiers.Select(c => TryAsync("POST", Sessions, new { registerId = register.Id }, c)));

        codes.Count(c => c.Status == HttpStatusCode.Created).ShouldBe(1);
        codes.Where(c => c.Status != HttpStatusCode.Created).ShouldAllBe(c => c.Status == HttpStatusCode.Conflict && c.Code == "receivables.cash_session.register_busy");
        Array.ForEach(cashiers, c => c.Dispose());
    }

    [Fact]
    public async Task A_cashier_opening_two_registers_at_once_only_gets_one()
    {
        var registers = new[] { await RegisterAsync("C1"), await RegisterAsync("C2"), await RegisterAsync("C3") };
        using var cashier = await UserAsync(DefaultRoles.Cashier);

        var codes = await Task.WhenAll(registers.Select(r => TryAsync("POST", Sessions, new { registerId = r.Id }, cashier)));

        codes.Count(c => c.Status == HttpStatusCode.Created).ShouldBe(1);
        codes.Where(c => c.Status != HttpStatusCode.Created).ShouldAllBe(c => c.Status == HttpStatusCode.Conflict && c.Code == "receivables.cash_session.cashier_busy");
    }

    [Fact]
    public async Task Cash_goes_in_and_out_of_the_own_session_with_its_reason_and_the_expected_amount_is_not_revealed()
    {
        var register = await RegisterAsync("C1");
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, register.Id, new { amount = "100000" });
        var route = $"{Sessions}/{session.Session.Id}/movements";

        await OkAsync<CashSessionResponse>("POST", route, Movement("in", "replenishment", "50000"), cashier);
        var after = await OkAsync<CashSessionResponse>("POST", route, Movement("out", "bank_deposit", "900000"), cashier);

        after.Movements.Select(m => (m.Kind, m.Concept, m.Amount)).ShouldBe(
            [("opening", "opening", 100000m), ("in", "replenishment", 50000m), ("out", "bank_deposit", 900000m)],
            "Sacar más de lo que hay no se rechaza: diría cuánto debería haber.");
        var raw = await cashier.GetStringAsync(new Uri($"{Sessions}/current", UriKind.Relative), Ct);
        raw.ShouldNotContain("expected");
        raw.ShouldNotContain("balance");

        (await CodeAsync("POST", route, HttpStatusCode.BadRequest, Movement("in", "expense", "1"), cashier)).ShouldBe("receivables.cash.concept_invalid");
        (await CodeAsync("POST", route, HttpStatusCode.BadRequest, Movement("out", "expense", "1.123", "USD"), cashier)).ShouldBe("receivables.cash.amount_invalid");
        (await CodeAsync("POST", route, HttpStatusCode.BadRequest, Movement("out", "expense", "1", "XXQ"), cashier)).ShouldBe("receivables.currency_unknown");
        foreach (var invalid in new[] { Movement("opening", "opening", "1"), Movement("out", "expense", "0"), Movement("out", "expense", "1", note: "") })
        {
            await CodeAsync("POST", route, HttpStatusCode.BadRequest, invalid, cashier);
        }
    }

    [Fact]
    public async Task The_opening_float_is_declared_once_per_currency_and_a_rejected_opening_leaves_nothing()
    {
        var register = await RegisterAsync("C1");
        using var cashier = await UserAsync(DefaultRoles.Cashier);

        var repeated = new { registerId = register.Id, opening = new object[] { new { amount = "1" }, new { currency = "COP", amount = "2" } } };
        (await CodeAsync("POST", Sessions, HttpStatusCode.BadRequest, repeated, cashier)).ShouldBe("receivables.cash.currency_repeated");

        using var current = await cashier.GetAsync($"{Sessions}/current", Ct);
        current.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Another_cashier_cannot_touch_nor_see_the_session_but_the_accountant_sees_it()
    {
        var register = await RegisterAsync("C1");
        using var owner = await UserAsync(DefaultRoles.Cashier);
        using var other = await UserAsync(DefaultRoles.Cashier);
        using var accountant = await UserAsync(DefaultRoles.Accountant);
        var session = (await OpenAsync(owner, register.Id)).Session.Id;

        (await CodeAsync("POST", $"{Sessions}/{session}/movements", HttpStatusCode.NotFound, Movement("out", "expense", "1"), other))
            .ShouldBe("receivables.cash_session.not_found");
        (await CodeAsync("GET", $"{Sessions}/{session}", HttpStatusCode.Forbidden, null, other)).ShouldBe("auth.permission_denied");
        (await CodeAsync("GET", Sessions, HttpStatusCode.Forbidden, null, other)).ShouldBe("auth.permission_denied");

        (await GetAsync<CashSessionResponse>($"{Sessions}/{session}", accountant)).Session.RegisterCode.ShouldBe("C1");
        (await GetAsync<CursorPage<CashSessionSummaryResponse>>($"{Sessions}?status=open&registerId={register.Id}", accountant)).Items.Single().Id.ShouldBe(session);
        (await GetAsync<CursorPage<CashSessionSummaryResponse>>($"{Sessions}?status=closed", accountant)).Items.ShouldBeEmpty();
        (await CodeAsync("POST", Sessions, HttpStatusCode.Forbidden, new { registerId = register.Id }, accountant)).ShouldBe("auth.permission_denied");
        (await CodeAsync("POST", $"{Sessions}/{session}/movements", HttpStatusCode.NotFound, Movement("out", "expense", "1"), _client))
            .ShouldBe("receivables.cash_session.not_found", "Ni el administrador mueve el efectivo del que responde otro.");
    }

    [Fact]
    public async Task A_register_is_managed_by_the_administrator_and_not_by_the_cashier_nor_the_seller()
    {
        var register = await RegisterAsync("C1");
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        using var seller = await UserAsync(DefaultRoles.Seller);
        var body = new { code = "C1", name = "Mostrador", isActive = true, rowVersion = register.RowVersion };

        (await CodeAsync("POST", Registers, HttpStatusCode.Forbidden, NewRegister("C2", _structure.BranchA), cashier)).ShouldBe("auth.permission_denied");
        (await CodeAsync("PUT", $"{Registers}/{register.Id}", HttpStatusCode.Forbidden, body, cashier)).ShouldBe("auth.permission_denied");
        (await CodeAsync("GET", Registers, HttpStatusCode.Forbidden, null, seller)).ShouldBe("auth.permission_denied");
        (await CodeAsync("GET", $"{Sessions}/current", HttpStatusCode.Forbidden, null, seller)).ShouldBe("auth.permission_denied");
        (await CodeAsync("POST", Sessions, HttpStatusCode.Forbidden, new { registerId = register.Id }, seller)).ShouldBe("auth.permission_denied");

        (await CodeAsync("POST", Registers, HttpStatusCode.Conflict, NewRegister("c1", _structure.BranchA))).ShouldBe("receivables.cash_register.code_taken");
        (await OkAsync<CashRegisterResponse>("POST", Registers, NewRegister("C1", _structure.BranchB))).BranchId.ShouldBe(_structure.BranchB, "El código es único por sucursal.");
        (await CodeAsync("POST", Registers, HttpStatusCode.BadRequest, NewRegister("C9", Guid.CreateVersion7()))).ShouldBe("receivables.branch_not_found");
    }

    [Fact]
    public async Task A_register_in_use_is_renamed_but_not_deactivated_and_an_inactive_one_does_not_open()
    {
        var register = await RegisterAsync("C1");
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = (await OpenAsync(cashier, register.Id)).Session.Id;

        var renamed = await OkAsync<CashRegisterResponse>(
            "PUT", $"{Registers}/{register.Id}", new { code = "C1", name = "Entrada", isActive = true, rowVersion = register.RowVersion });
        (renamed.Name, renamed.InUse).ShouldBe(("Entrada", true));
        (await CodeAsync("PUT", $"{Registers}/{register.Id}", HttpStatusCode.Conflict, new { code = "C1", name = "Vieja", isActive = true, rowVersion = register.RowVersion }))
            .ShouldBe("concurrency.conflict");
        (await CodeAsync("PUT", $"{Registers}/{register.Id}", HttpStatusCode.Conflict, new { code = "C1", name = "Entrada", isActive = false, rowVersion = renamed.RowVersion }))
            .ShouldBe("receivables.cash_register.in_use");

        await CloseAsync(cashier, session);

        (await CodeAsync("POST", $"{Sessions}/{session}/movements", HttpStatusCode.Conflict, Movement("out", "expense", "1"), cashier))
            .ShouldBe("receivables.cash_session.closed");
        await OkAsync<CashRegisterResponse>(
            "PUT", $"{Registers}/{register.Id}", new { code = "C1", name = "Entrada", isActive = false, rowVersion = renamed.RowVersion });
        (await CodeAsync("POST", Sessions, HttpStatusCode.Conflict, new { registerId = register.Id }, cashier)).ShouldBe("receivables.cash_register.inactive");
        (await GetAsync<CursorPage<CashRegisterResponse>>($"{Registers}?active=true", cashier)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_cashier_of_another_branch_neither_sees_nor_opens_the_registers_of_this_one()
    {
        var register = await RegisterAsync("C1");
        using var other = await UserAsync(DefaultRoles.Cashier, _structure.BranchB);

        (await GetAsync<CursorPage<CashRegisterResponse>>(Registers, other)).Items.ShouldBeEmpty();
        (await CodeAsync("POST", Sessions, HttpStatusCode.NotFound, new { registerId = register.Id }, other)).ShouldBe("receivables.cash_register.not_found");

        var role = await AccessTestData.CreateRoleAsync(
            _client, "Jefe de cajas", [ReceivablesPermissions.CashRegisterRead, ReceivablesPermissions.CashRegisterManage]);
        var user = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, user.Id, role.Id, "branch", _structure.BranchB);
        using var manager = _api.ClientFor(user);
        (await CodeAsync("POST", Registers, HttpStatusCode.Forbidden, NewRegister("C2", _structure.BranchA), manager)).ShouldBe("auth.scope_denied");
        (await CodeAsync("PUT", $"{Registers}/{register.Id}", HttpStatusCode.NotFound, new { code = "X", name = "X", isActive = true, rowVersion = register.RowVersion }, manager))
            .ShouldBe("receivables.cash_register.not_found");
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_touches_registers_and_sessions()
    {
        var register = await RegisterAsync("C1");
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = (await OpenAsync(cashier, register.Id, new { amount = "1" })).Session.Id;
        var stranger = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        using var intruder = _api.ClientFor(stranger);

        (await GetAsync<CursorPage<CashRegisterResponse>>(Registers, intruder)).Items.ShouldBeEmpty();
        (await GetAsync<CursorPage<CashSessionSummaryResponse>>(Sessions, intruder)).Items.ShouldBeEmpty();
        (await CodeAsync("GET", $"{Sessions}/{session}", HttpStatusCode.NotFound, null, intruder)).ShouldBe("receivables.cash_session.not_found");
        (await CodeAsync("POST", Sessions, HttpStatusCode.NotFound, new { registerId = register.Id }, intruder)).ShouldBe("receivables.cash_register.not_found");
        (await CodeAsync("POST", $"{Sessions}/{session}/movements", HttpStatusCode.NotFound, Movement("out", "expense", "1"), intruder))
            .ShouldBe("receivables.cash_session.not_found");
        (await CodeAsync("PUT", $"{Registers}/{register.Id}", HttpStatusCode.NotFound, new { code = "X", name = "X", isActive = true, rowVersion = register.RowVersion }, intruder))
            .ShouldBe("receivables.cash_register.not_found");

        // La segunda defensa: sin el filtro de EF, la base tampoco las muestra.
        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await connection.ExecuteAsync("SELECT set_config('app.tenant_id', @tenant, true)", new { tenant = stranger.TenantId.ToString() }, transaction);
        foreach (var table in new[] { "cash_register", "cash_session", "cash_movement" })
        {
            (await connection.ExecuteScalarAsync<long>($"SELECT count(*) FROM receivables.{table}", transaction: transaction)).ShouldBe(0, table);
        }
    }

    [Fact]
    public async Task A_cash_movement_can_be_neither_changed_nor_deleted_in_the_database()
    {
        var register = await RegisterAsync("C1");
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var movement = (await OpenAsync(cashier, register.Id, new { amount = "1000" })).Movements.Single().Id;

        await using var owner = await fixture.OpenOwnerConnectionAsync();
        foreach (var statement in new[] { "UPDATE receivables.cash_movement SET amount = 1 WHERE id = @movement", "DELETE FROM receivables.cash_movement WHERE id = @movement" })
        {
            await Should.ThrowAsync<PostgresException>(() => owner.ExecuteAsync(statement, new { movement }));
        }
    }

    [Fact]
    public async Task Opening_again_with_the_same_idempotency_key_returns_the_same_session()
    {
        var register = await RegisterAsync("C1");
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        cashier.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var first = await OpenAsync(cashier, register.Id, new { amount = "1000" });
        var retried = await OpenAsync(cashier, register.Id, new { amount = "1000" });

        retried.Session.Id.ShouldBe(first.Session.Id);
        retried.Movements.Count.ShouldBe(1);
    }

    private static object Movement(string kind, string concept, string amount, string? currency = null, string note = "Prueba") =>
        new { kind, concept, currency, amount, note };

    private static object NewRegister(string code, Guid branchId) => new { branchId, code, name = "Caja " + code, isActive = true };

    private Task<CashRegisterResponse> RegisterAsync(string code) =>
        OkAsync<CashRegisterResponse>("POST", Registers, NewRegister(code, _structure.BranchA));

    private Task<CashSessionResponse> OpenAsync(HttpClient client, Guid registerId, params object[] opening) =>
        OkAsync<CashSessionResponse>("POST", Sessions, new { registerId, opening }, client);

    private Task<CashSessionResponse> CloseAsync(HttpClient client, Guid session) =>
        OkAsync<CashSessionResponse>("POST", $"{Sessions}/{session}/close", new { counts = Array.Empty<object>() }, client);

    /// <summary>Un usuario nuevo con ese rol predefinido en la sucursal (A, si no se dice).</summary>
    private async Task<HttpClient> UserAsync(string role, Guid? branch = null)
    {
        var user = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, user.Id, PredefinedRoles.All.Single(r => r.Value == role).Key, "branch", branch ?? _structure.BranchA);
        return _api.ClientFor(user);
    }

    private static async Task<T> GetAsync<T>(string route, HttpClient client)
    {
        using var response = await client.GetAsync(route, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<T> OkAsync<T>(string method, string route, object body, HttpClient? client = null)
    {
        using var response = await AccessTestData.SendAsync(client ?? _client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body, HttpClient? client = null)
    {
        var (actual, code) = await TryAsync(method, route, body, client ?? _client);
        actual.ShouldBe(status, $"{method} {route}: {code}");
        return code!;
    }

    private static async Task<(HttpStatusCode Status, string? Code)> TryAsync(string method, string route, object? body, HttpClient client)
    {
        using var response = await AccessTestData.SendAsync(client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, response.IsSuccessStatusCode ? null : JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
    }
}
