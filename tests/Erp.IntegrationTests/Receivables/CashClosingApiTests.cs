using System.Globalization;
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
using Erp.Modules.Organization.Domain;
using Erp.Modules.Platform.Endpoints;
using Erp.Modules.Receivables.Endpoints;
using Npgsql;

namespace Erp.IntegrationTests.Receivables;

/// <summary>Recibos ligados al turno, conteo a ciegas, cierre y revisión de diferencias (ADR-0033) con Erp.Api sobre PostgreSQL.</summary>
public sealed class CashClosingApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Receipts = ReceivablesEndpoints.RoutePrefix + "/receipts";
    private const string Sessions = CashEndpoints.SessionsRoute;

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private TestStructure _structure = null!;
    private Guid _customer;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        foreach (var branch in new[] { _structure.BranchA, _structure.BranchB })
        {
            var prefix = branch == _structure.BranchA ? "RA" : "RB";
            var from = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-400);
            await OrganizationTestData.SaveAsync(fixture.AppServices, _admin.TenantId, NumberingSeries.Create(
                _structure.Company, branch, new SeriesDetails("receivables.receipt", prefix, prefix + "-", 1, null, null, from, null, false, null, null, true)).Value);
        }

        foreach (var currency in new[] { "COP", "USD" })
        {
            await OkAsync<JsonElement>("PUT", $"/api/v1/currencies/{currency}", new { rounding = "half_up", isActive = true });
        }

        _customer = (await OkAsync<JsonElement>("POST", "/api/v1/parties", new
        {
            kind = "organization", idType = "tax_id", idNumber = "900500", legalName = "Cliente 900500", isActive = true,
        })).GetProperty("id").GetGuid();
        await OkAsync<JsonElement>("PUT", $"/api/v1/parties/{_customer}/roles/customer", new { isActive = true });
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Closing_compares_the_count_with_the_float_the_cash_collected_and_what_went_in_and_out()
    {
        await RateAsync();
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, "C1", new { amount = "100000" }, new { currency = "USD", amount = "20" });
        var receipt = await ReceiptAsync(cashier, new { method = "cash", amount = "50000" }, new { method = "card", amount = "30000", reference = "V1" });
        await ReceiptAsync(cashier, new { method = "cash", amount = "10", currency = "USD" });
        await MoveAsync(cashier, session, "in", "replenishment", "5000");
        await MoveAsync(cashier, session, "out", "bank_deposit", "40000");
        receipt.Payment.CashSessionId.ShouldBe(session);

        var closed = await CloseAsync(cashier, session, ("COP", "115000"), ("USD", "29"));

        closed.Session.Status.ShouldBe("pending_review");
        closed.Session.ClosedAt.ShouldNotBeNull();
        closed.Counts.Select(c => (c.Currency, c.Expected, c.Counted, c.Difference, c.DifferenceBase)).ShouldBe(
            [("COP", 115000m, 115000m, 0m, 0m), ("USD", 30m, 29m, -1m, -4000m)], "La tarjeta no entra en el arqueo.");
        closed.Collected.Select(c => (c.Method, c.Currency, c.Amount, c.Receipts)).ShouldBe(
            [("card", "COP", 30000m, 1), ("cash", "COP", 50000m, 1), ("cash", "USD", 10m, 1)]);
        (await GetAsync<CursorPage<PaymentSummaryResponse>>($"{Receipts}?cashSessionId={session}", cashier)).Items.Count.ShouldBe(2);
        using var current = await cashier.GetAsync($"{Sessions}/current", Ct);
        current.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await OpenAsync(cashier, "C2")).ShouldNotBe(session, "Cerrado el turno, puede abrir otro.");
    }

    [Fact]
    public async Task While_the_session_is_open_nobody_sees_what_was_collected_and_a_missing_currency_is_named_without_its_amount()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        using var accountant = await UserAsync(DefaultRoles.Accountant);
        var session = await OpenAsync(cashier, "C1", new { amount = "77000" });
        await ReceiptAsync(cashier, new { method = "cash", amount = "1234" });

        foreach (var (client, route) in new[] { (cashier, $"{Sessions}/current"), (accountant, $"{Sessions}/{session}") })
        {
            var seen = await GetAsync<CashSessionResponse>(route, client);
            (seen.Counts.Count, seen.Collected.Count).ShouldBe((0, 0));
        }

        using var rejected = await AccessTestData.SendAsync(cashier, "POST", $"{Sessions}/{session}/close", new { counts = Array.Empty<object>() });
        var text = await rejected.Content.ReadAsStringAsync(Ct);
        rejected.StatusCode.ShouldBe(HttpStatusCode.BadRequest, text);
        text.ShouldContain("receivables.cash.count_missing");
        text.ShouldContain("COP");
        text.ShouldNotContain("78234");
        (await GetAsync<CashSessionResponse>($"{Sessions}/current", cashier)).Session.Status.ShouldBe("open");

        (await CloseCodeAsync(cashier, session, HttpStatusCode.BadRequest, ("COP", "1"), ("COP", "2"))).ShouldBe("receivables.cash.currency_repeated");
        (await CloseAsync(cashier, session, ("COP", "78234"))).Session.Status.ShouldBe("closed");
        (await CloseCodeAsync(cashier, session, HttpStatusCode.Conflict, ("COP", "78234"))).ShouldBe("receivables.cash_session.closed");
    }

    [Fact]
    public async Task Taxes_on_a_cash_payment_are_part_of_the_expected_cash()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, "C1");
        var receipt = await ReceiptAsync(cashier, new { method = "cash", amount = "10000" });
        await using (var owner = await fixture.OpenOwnerConnectionAsync())
        {
            await owner.ExecuteAsync(
                """
                INSERT INTO receivables.payment_tax (tenant_id, id, payment_id, line_id, tax_code, rate, tax_base, amount, base_amount, created_at, created_by)
                SELECT tenant_id, gen_random_uuid(), payment_id, id, 'x', 3, amount, 300, 300, created_at, created_by
                  FROM receivables.payment_line WHERE payment_id = @Id
                """,
                new { receipt.Payment.Id });
        }

        (await CloseAsync(cashier, session, ("COP", "10300"))).Counts.Single().Difference.ShouldBe(0m);
    }

    [Fact]
    public async Task A_difference_within_the_tolerance_of_the_branch_needs_no_review()
    {
        await SetParameterAsync("receivables.cash.tolerance", "500");
        using var cashier = await UserAsync(DefaultRoles.Cashier);

        (await CloseAsync(cashier, await OpenAsync(cashier, "C1", new { amount = "1000" }), ("COP", "500"))).Session.Status.ShouldBe("closed");
        (await CloseAsync(cashier, await OpenAsync(cashier, "C2", new { amount = "1000" }), ("COP", "1501"))).Session.Status.ShouldBe("pending_review");
    }

    [Fact]
    public async Task A_currency_without_any_rate_is_rejected_the_same_with_or_without_a_difference()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, "C1", new { amount = "1000" });

        foreach (var amount in new[] { "0", "1" })
        {
            (await CloseCodeAsync(cashier, session, HttpStatusCode.UnprocessableEntity, ("COP", "1000"), ("USD", amount))).ShouldBe("currencies.rate.not_available");
        }

        var movement = new { kind = "in", concept = "other", currency = "USD", amount = "5", note = "Prueba" };
        (await CodeAsync("POST", $"{Sessions}/{session}/movements", HttpStatusCode.UnprocessableEntity, movement, cashier)).ShouldBe("currencies.rate.not_available");
        (await CloseAsync(cashier, session, ("COP", "1000"))).Session.Status.ShouldBe("closed", "El rechazo no dejó nada a medias.");
    }

    [Fact]
    public async Task The_accounting_export_carries_what_went_in_and_out_and_the_differences_but_not_the_float()
    {
        await RateAsync();
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, "C1", new { amount = "100000" }, new { currency = "USD", amount = "20" });
        await MoveAsync(cashier, session, "in", "replenishment", "5000");
        await MoveAsync(cashier, session, "in", "other", "700");
        await MoveAsync(cashier, session, "out", "bank_deposit", "40000");
        await MoveAsync(cashier, session, "out", "expense", "300");
        (await ExportAsync()).ShouldNotContain(r => r.Category.StartsWith("cash.over", StringComparison.Ordinal) || r.Category.StartsWith("cash.short", StringComparison.Ordinal));

        // Debía haber 65.400 COP y 20 USD: sobran 100 COP y falta 1 USD.
        await CloseAsync(cashier, session, ("COP", "65500"), ("USD", "19"));

        var rows = await ExportAsync();
        rows.Where(r => !r.Category.StartsWith("treasury", StringComparison.Ordinal))
            .Select(r => (r.Category, r.Debit, r.Credit, r.Amount, r.Rate, r.Description)).ShouldBe(
            [
                ("cash.in.other.cop", 0m, 700m, -700m, 1m, "Prueba"),
                ("cash.out.bank_deposit.cop", 40000m, 0m, 40000m, 1m, "Prueba"),
                ("cash.out.expense.cop", 300m, 0m, 300m, 1m, "Prueba"),
                ("cash.over.cop", 0m, 100m, -100m, 1m, "Fin del día"),
                ("cash.short.usd", 4000m, 0m, 1m, 4000m, "Fin del día"),
            ],
            ignoreOrder: true);
        rows.Where(r => r.Category == "treasury.cash.cop").Sum(r => r.Debit - r.Credit).ShouldBe(700m - 40000m - 300m + 100m, "La base y su reposición no son asiento.");
        rows.Where(r => r.Category == "treasury.cash.usd").Sum(r => r.Debit - r.Credit).ShouldBe(-4000m);
        rows.GroupBy(r => r.Document).ShouldAllBe(g => g.Sum(r => r.Debit) == g.Sum(r => r.Credit));
        rows.ShouldAllBe(r => r.Number == "C1");
        (await ExportAsync(daysAgo: 30)).ShouldBeEmpty("Cada asiento va en su fecha.");

        // Con cuentas propias, lo que falte por asignar se nombra.
        await OkAsync<JsonElement>("PUT", $"{ReceivablesEndpoints.RoutePrefix}/accounting/layouts/contable", new
        {
            name = "Contable", delimiter = ",", dateFormat = "yyyy-MM-dd", decimalSeparator = ".", includeHeader = true,
            columns = new[] { new { field = "account" } }, accounts = new Dictionary<string, string> { ["treasury"] = "1", ["cash.in"] = "2", ["cash.out"] = "3", ["cash.over"] = "4" },
        });
        using var unmapped = await _client.GetAsync(ExportRoute(0) + "&layout=contable", Ct);
        var text = await unmapped.Content.ReadAsStringAsync(Ct);
        text.ShouldContain("receivables.export.unmapped_categories");
        text.ShouldContain("cash.short.usd");
        text.ShouldNotContain("cash.over");
    }

    [Fact]
    public async Task A_review_does_not_change_the_entries_already_exported()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        using var accountant = await UserAsync(DefaultRoles.Accountant);
        var session = await OpenAsync(cashier, "C1", new { amount = "1000" });
        await CloseAsync(cashier, session, ("COP", "900"));

        var pending = await ExportAsync();
        pending.Count.ShouldBe(2, "La diferencia se registra al cerrar, sin esperar la revisión.");
        await OkAsync<CashSessionResponse>("POST", $"{Sessions}/{session}/review", new { note = "Se descuenta" }, accountant);

        (await ExportAsync()).ShouldBe(pending);
    }

    [Fact]
    public async Task A_difference_is_reviewed_by_someone_else_with_permission_and_only_once()
    {
        var register = await RegisterAsync("C1");
        var opened = await OkAsync<CashSessionResponse>("POST", Sessions, new { registerId = register, opening = new[] { new { amount = "1000" } } });
        var session = opened.Session.Id;
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        using var accountant = await UserAsync(DefaultRoles.Accountant);
        using var elsewhere = await UserAsync(DefaultRoles.Accountant, _structure.BranchB);
        var route = $"{Sessions}/{session}/review";
        var body = new { note = "Se dio mal un cambio" };

        (await CodeAsync("POST", route, HttpStatusCode.Conflict, body, accountant)).ShouldBe("receivables.cash_session.not_pending");
        await CloseAsync(_client, session, ("COP", "900"));
        (await GetAsync<CursorPage<CashSessionSummaryResponse>>($"{Sessions}?status=pending_review", accountant)).Items.Single().Id.ShouldBe(session);

        (await CodeAsync("POST", route, HttpStatusCode.Conflict, body, _client)).ShouldBe("receivables.cash_session.review_own", "Ni siendo administrador.");
        (await CodeAsync("POST", route, HttpStatusCode.Forbidden, body, cashier)).ShouldBe("auth.permission_denied");
        (await CodeAsync("POST", route, HttpStatusCode.NotFound, body, elsewhere)).ShouldBe("receivables.cash_session.not_found");
        await CodeAsync("POST", route, HttpStatusCode.BadRequest, new { note = "" }, accountant);

        var reviewed = await OkAsync<CashSessionResponse>("POST", route, body, accountant);
        (reviewed.Session.Status, reviewed.ReviewNote, reviewed.Counts.Single().Difference).ShouldBe(("reviewed", "Se dio mal un cambio", -100m));
        reviewed.ReviewerName.ShouldNotBeNullOrEmpty();
        (await CodeAsync("POST", route, HttpStatusCode.Conflict, body, accountant)).ShouldBe("receivables.cash_session.not_pending");
        (await CodeAsync("GET", $"{Sessions}?status=otro", HttpStatusCode.BadRequest, null, accountant)).ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_branch_can_demand_an_open_session_to_collect_cash_but_not_to_collect_by_card()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        (await ReceiptAsync(cashier, new { method = "cash", amount = "1" })).Payment.CashSessionId.ShouldBeNull("Apagado por defecto: se cobra como siempre.");
        await SetParameterAsync("receivables.cash.session_required", "true");

        (await CodeAsync("POST", Receipts, HttpStatusCode.Conflict, Receipt(_structure.BranchA, new { method = "cash", amount = "1" }), cashier))
            .ShouldBe("receivables.cash_session.required");
        (await ReceiptAsync(cashier, new { method = "card", amount = "1", reference = "V1" })).Payment.Number.ShouldBe("RA-2", "El rechazo no gastó consecutivo.");
        var session = await OpenAsync(cashier, "C1");
        (await ReceiptAsync(cashier, new { method = "cash", amount = "1" })).Payment.CashSessionId.ShouldBe(session);

        // El turno abierto en la sucursal A no sirve para la B, que además no lo exige.
        var elsewhere = await OkAsync<PaymentResponse>("POST", Receipts, Receipt(_structure.BranchB, new { method = "cash", amount = "1" }));
        elsewhere.Payment.CashSessionId.ShouldBeNull();
    }

    [Fact]
    public async Task Receipts_recorded_while_the_session_closes_are_either_in_the_count_or_out_of_the_session()
    {
        await SetParameterAsync("receivables.cash.session_required", "true");
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, "C1", new { amount = "1000" });
        await ReceiptAsync(cashier, new { method = "cash", amount = "1" });

        var receipts = Enumerable.Range(0, 8)
            .Select(_ => TryAsync("POST", Receipts, Receipt(_structure.BranchA, new { method = "cash", amount = "10" }), cashier)).ToList();
        var closing = CloseAsync(cashier, session, ("COP", "0"));
        var results = await Task.WhenAll(receipts);
        var closed = await closing;

        var accepted = results.Count(r => r.Status == HttpStatusCode.Created);
        results.Where(r => r.Status != HttpStatusCode.Created).ShouldAllBe(r => r.Code == "receivables.cash_session.required");
        closed.Counts.Single().Expected.ShouldBe(1001m + (10m * accepted));
        (await GetAsync<CashSessionResponse>($"{Sessions}/{session}", _client)).Collected.Single().Receipts.ShouldBe(1 + accepted);
    }

    [Fact]
    public async Task Closing_twice_at_once_counts_once()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, "C1", new { amount = "1000" });
        var body = CountsBody(("COP", "1000"));

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => TryAsync("POST", $"{Sessions}/{session}/close", body, cashier)));

        results.Count(r => r.Status == HttpStatusCode.OK).ShouldBe(1);
        results.Where(r => r.Status != HttpStatusCode.OK).ShouldAllBe(r => r.Code == "receivables.cash_session.closed");
        (await GetAsync<CashSessionResponse>($"{Sessions}/{session}", _client)).Counts.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Only_the_cashier_of_the_session_closes_it_and_another_tenant_does_not_see_it()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        using var other = await UserAsync(DefaultRoles.Cashier);
        using var seller = await UserAsync(DefaultRoles.Seller);
        var session = await OpenAsync(cashier, "C1", new { amount = "1000" });
        var stranger = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        using var intruder = _api.ClientFor(stranger);

        foreach (var client in new[] { other, _client, intruder })
        {
            (await CloseCodeAsync(client, session, HttpStatusCode.NotFound, ("COP", "0"))).ShouldBe("receivables.cash_session.not_found");
        }

        (await CloseCodeAsync(seller, session, HttpStatusCode.Forbidden, ("COP", "0"))).ShouldBe("auth.permission_denied");
        await CloseAsync(cashier, session, ("COP", "0"));
        (await CodeAsync("POST", $"{Sessions}/{session}/review", HttpStatusCode.NotFound, new { note = "x" }, intruder)).ShouldBe("receivables.cash_session.not_found");
        (await GetAsync<CursorPage<PaymentSummaryResponse>>($"{Receipts}?cashSessionId={session}", intruder)).Items.ShouldBeEmpty();

        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await connection.ExecuteAsync("SELECT set_config('app.tenant_id', @tenant, true)", new { tenant = stranger.TenantId.ToString() }, transaction);
        (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM receivables.cash_count", transaction: transaction)).ShouldBe(0);
    }

    [Fact]
    public async Task The_database_itself_rejects_changing_a_count_or_reviewing_the_own_session()
    {
        using var cashier = await UserAsync(DefaultRoles.Cashier);
        var session = await OpenAsync(cashier, "C1", new { amount = "1000" });
        await CloseAsync(cashier, session, ("COP", "0"));

        await using var owner = await fixture.OpenOwnerConnectionAsync();
        foreach (var statement in new[]
                 {
                     "UPDATE receivables.cash_count SET counted = 1000, difference = 0 WHERE session_id = @session",
                     "DELETE FROM receivables.cash_count WHERE session_id = @session",
                     "UPDATE receivables.cash_session SET reviewed_at = now(), reviewed_by = cashier_id WHERE id = @session",
                 })
        {
            await Should.ThrowAsync<PostgresException>(() => owner.ExecuteAsync(statement, new { session }));
        }
    }

    private string ExportRoute(int daysAgo)
    {
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-daysAgo);
        return $"{ReceivablesEndpoints.RoutePrefix}/accounting/export?companyId={_structure.Company}&from={day.AddDays(-1):yyyy-MM-dd}&to={day.AddDays(1):yyyy-MM-dd}";
    }

    /// <summary>La exportación sin formato: los encabezados son los nombres de los campos.</summary>
    private async Task<List<ExportRow>> ExportAsync(int daysAgo = 0)
    {
        using var response = await _client.GetAsync(ExportRoute(daysAgo), Ct);
        var text = (await response.Content.ReadAsStringAsync(Ct)).TrimStart('\uFEFF');
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(',')).ToList();
        string Field(string[] line, string name) => line[Array.IndexOf(lines[0], name)];
        decimal Number(string[] line, string name) => decimal.Parse(Field(line, name), CultureInfo.InvariantCulture);
        return
        [
            .. lines.Skip(1).Select(l => new ExportRow(
                Field(l, "document_id"), Field(l, "number"), Field(l, "category"), Number(l, "debit"), Number(l, "credit"), Number(l, "amount"),
                Number(l, "rate"), Field(l, "description"))),
        ];
    }

    private sealed record ExportRow(
        string Document, string Number, string Category, decimal Debit, decimal Credit, decimal Amount, decimal Rate, string Description);

    private object Receipt(Guid branchId, params object[] lines) => new { branchId, partyId = _customer, lines, applications = Array.Empty<object>() };

    private Task<PaymentResponse> ReceiptAsync(HttpClient client, params object[] lines) =>
        OkAsync<PaymentResponse>("POST", Receipts, Receipt(_structure.BranchA, lines), client);

    private Task<JsonElement> RateAsync() => OkAsync<JsonElement>("POST", "/api/v1/currencies/rates", new
    {
        from = "USD", to = "COP", rateType = "official", valueDate = DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd", null), valueTime = "00:00:00", rate = "4000",
    });

    private async Task SetParameterAsync(string key, string value) => await OkAsync<JsonElement>(
        "PUT", $"{TenantSettingsEndpoints.ParametersRoute}/{key}", new { companyId = _structure.Company, branchId = _structure.BranchA, value });

    private async Task<Guid> RegisterAsync(string code) => (await OkAsync<CashRegisterResponse>(
        "POST", CashEndpoints.RegistersRoute, new { branchId = _structure.BranchA, code, name = "Caja " + code, isActive = true })).Id;

    /// <summary>Crea la caja y abre en ella el turno de ese usuario.</summary>
    private async Task<Guid> OpenAsync(HttpClient client, string code, params object[] opening) =>
        (await OkAsync<CashSessionResponse>("POST", Sessions, new { registerId = await RegisterAsync(code), opening }, client)).Session.Id;

    private Task<CashSessionResponse> MoveAsync(HttpClient client, Guid session, string kind, string concept, string amount) =>
        OkAsync<CashSessionResponse>("POST", $"{Sessions}/{session}/movements", new { kind, concept, amount, note = "Prueba" }, client);

    private static object CountsBody(params (string Currency, string Amount)[] counts) =>
        new { counts = counts.Select(c => new { currency = c.Currency, amount = c.Amount }).ToArray(), note = "Fin del día" };

    private Task<CashSessionResponse> CloseAsync(HttpClient client, Guid session, params (string Currency, string Amount)[] counts) =>
        OkAsync<CashSessionResponse>("POST", $"{Sessions}/{session}/close", CountsBody(counts), client);

    private static Task<string> CloseCodeAsync(HttpClient client, Guid session, HttpStatusCode status, params (string Currency, string Amount)[] counts) =>
        CodeAsync("POST", $"{Sessions}/{session}/close", status, CountsBody(counts), client);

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
        response.IsSuccessStatusCode.ShouldBeTrue($"{method} {route}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private static async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body, HttpClient client)
    {
        var (actual, code) = await TryAsync(method, route, body, client);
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
