using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Currencies;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Currencies.Endpoints;
using Erp.Modules.Currencies.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Currencies;

/// <summary>Monedas y tasas con Erp.Api y PostgreSQL reales.</summary>
public sealed class CurrenciesApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Denied = "auth.permission_denied";

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture);
        _admin = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true, name: "Ana");
        _client = _api.ClientFor(_admin);
        foreach (var code in new[] { "USD", "VES", "CLP" })
        {
            await EnableAsync(_client, code);
        }
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Theory]
    [InlineData("935.4819")]
    [InlineData("0.0000000001")]
    [InlineData("99999999999999.1234567891")]
    public async Task A_rate_is_stored_and_read_without_losing_a_decimal(string rate)
    {
        var created = await RegisterAsync(rate);

        created.Rate.ShouldBe(decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture));
        (created.Status, created.Source, created.CreatedBy).ShouldBe(("current", "manual", "Ana Prueba"));
        var json = await _client.GetFromJsonAsync<JsonElement>(CurrenciesEndpoints.RatesRoute, Ct);
        json.GetProperty("items")[0].GetProperty("rate").GetString()!.TrimEnd('0').ShouldBe(rate.TrimEnd('0'));
    }

    [Fact]
    public async Task The_rate_in_force_at_the_requested_date_and_time_is_used()
    {
        await RegisterAsync("10", "2026-03-06", "00:00:00");
        var afternoon = await RegisterAsync("20", "2026-03-06", "14:00:00");
        await RegisterAsync("30", "2026-03-09", "00:00:00");

        (await ConvertAsync("2026-03-06", "13:59:59")).Amount.ShouldBe(10m);
        var exact = await ConvertAsync("2026-03-06", "14:00:00");
        (exact.Amount, exact.Rate!.Id, exact.Rate.IsStale).ShouldBe((20m, afternoon.Id, false));
        var weekend = await ConvertAsync("2026-03-08", "10:00:00");
        (weekend.Amount, weekend.Rate!.IsStale, weekend.Rate.AgeInDays).ShouldBe((20m, true, 2));
        (await ConvertAsync("2026-03-09", null)).Amount.ShouldBe(30m);

        (await CodeAsync("POST", CurrenciesEndpoints.ConversionRoute, HttpStatusCode.UnprocessableEntity, Conversion("2026-03-05", "23:59:59")))
            .ShouldBe("currencies.rate.not_available", "Nunca se usa una tasa futura.");
    }

    [Fact]
    public async Task Converting_back_divides_by_the_same_rate()
    {
        var rate = await RegisterAsync("935.4819");

        var there = await ConvertAsync("2026-03-02", null, amount: "100");
        there.Amount.ShouldBe(93548.19m);
        var back = await OkAsync<ConversionResponse>("POST", CurrenciesEndpoints.ConversionRoute, new
        {
            amount = "93548.19", from = "VES", to = "USD", date = "2026-03-02", rateType = "official",
        });

        (back.Amount, back.Rate!.Inverted, back.Rate.Id).ShouldBe((100m, true, rate.Id));
        (await CodeAsync("POST", CurrenciesEndpoints.RatesRoute, HttpStatusCode.Conflict, Rate("0.001", "2026-03-03", from: "VES", to: "USD")))
            .ShouldBe("currencies.rate.opposite_exists");
    }

    [Fact]
    public async Task Correcting_keeps_the_previous_rate_and_explains_the_change()
    {
        var wrong = await RegisterAsync("93.5");
        (await CodeAsync("POST", CurrenciesEndpoints.RatesRoute, HttpStatusCode.Conflict, Rate("935"))).ShouldBe("currencies.rate.already_exists");

        var right = await OkAsync<ExchangeRateResponse>("POST", $"{RateRoute(wrong.Id)}/correction", new { rate = "935", reason = "Error de tecleo" });

        (await ConvertAsync("2026-03-02", null)).Rate!.Id.ShouldBe(right.Id);
        (await ListAsync()).Single().Id.ShouldBe(right.Id);
        var history = (await GetAsync<ExchangeRateHistoryResponse>($"{RateRoute(wrong.Id)}/history")).Items;
        history.Select(r => (r.Id, r.Rate, r.Status, r.Reason)).ShouldBe(
            [(right.Id, 935m, "current", "Error de tecleo"), (wrong.Id, 93.5m, "replaced", null)]);
        (await CodeAsync("POST", $"{RateRoute(wrong.Id)}/correction", HttpStatusCode.Conflict, new { rate = "1", reason = "x" }))
            .ShouldBe("currencies.rate.not_current");
        (await GetAsync<CursorPage<RateDocument>>($"{RateRoute(wrong.Id)}/documents")).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_annulled_rate_is_not_used_and_can_be_registered_again()
    {
        var rate = await RegisterAsync("5");

        (await OkAsync<ExchangeRateResponse>("POST", $"{RateRoute(rate.Id)}/annulment", new { reason = "Fecha equivocada" })).Status.ShouldBe("void");

        (await ListAsync()).ShouldBeEmpty();
        await CodeAsync("POST", CurrenciesEndpoints.ConversionRoute, HttpStatusCode.UnprocessableEntity, Conversion("2026-03-02", null));
        await RegisterAsync("6");
        (await ConvertAsync("2026-03-02", null)).Amount.ShouldBe(6m);
    }

    [Fact]
    public async Task Simultaneous_corrections_leave_only_one()
    {
        var rate = await RegisterAsync("5");

        var responses = await Task.WhenAll(Enumerable.Range(1, 6).Select(i =>
            SendAsync("POST", $"{RateRoute(rate.Id)}/correction", new { rate = i + 10, reason = "Simultánea" })));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(5);
        (await ListAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Simultaneous_rates_in_opposite_directions_leave_only_one()
    {
        var responses = await Task.WhenAll(
            SendAsync("POST", CurrenciesEndpoints.RatesRoute, Rate("900")),
            SendAsync("POST", CurrenciesEndpoints.RatesRoute, Rate("0.001", from: "VES", to: "USD")));

        responses.Select(r => r.StatusCode).ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict], ignoreOrder: true);
    }

    [Theory]
    [InlineData("UPDATE currencies.exchange_rate SET rate = 1")]
    [InlineData("DELETE FROM currencies.exchange_rate")]
    public async Task Not_even_sql_can_change_a_rate(string sql)
    {
        await RegisterAsync("5");

        var error = await Should.ThrowAsync<PostgresException>(() => fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId,
            async (services, ct) =>
            {
                var db = services.GetRequiredService<CurrenciesDbContext>();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            },
            Ct));

        error.SqlState.ShouldBe(PostgresErrorCodes.RestrictViolation);
    }

    [Fact]
    public async Task The_list_is_filtered_and_paged_from_the_newest()
    {
        await RegisterAsync("1", "2026-03-01");
        await RegisterAsync("2", "2026-03-02", "08:00:00");
        await RegisterAsync("3", "2026-03-02", "12:00:00");
        await OkAsync<ExchangeRateResponse>("POST", CurrenciesEndpoints.RatesRoute, Rate("9", "2026-03-02", to: "CLP"), HttpStatusCode.Created);

        var page = await GetAsync<CursorPage<ExchangeRateResponse>>(CurrenciesEndpoints.RatesRoute + "?to=VES&limit=2");
        page.Items.Select(r => r.Rate).ShouldBe([3m, 2m]);
        (await GetAsync<CursorPage<ExchangeRateResponse>>($"{CurrenciesEndpoints.RatesRoute}?to=VES&limit=2&cursor={page.NextCursor}"))
            .Items.Select(r => r.Rate).ShouldBe([1m]);
        (await GetAsync<CursorPage<ExchangeRateResponse>>(CurrenciesEndpoints.RatesRoute + "?dateFrom=2026-03-01&dateTo=2026-03-01"))
            .Items.Select(r => r.Rate).ShouldBe([1m]);
    }

    [Fact]
    public async Task A_file_is_checked_first_and_saved_completely_or_not_at_all()
    {
        await RegisterAsync("935.4819", "2026-03-01");
        const string Good = "from;to;type;date;time;rate\r\nUSD;VES;official;2026-03-01;;935,4819\r\nUSD;VES;official;2026-03-02;14:30;936,0000000001\r\n";
        const string Bad = Good + "USD;VES;official;2026-03-03;;1.234,5\nUSD;EUR;official;2026-03-03;;1\nVES;USD;official;2026-03-03;;1\n" +
            "USD;VES;official;2026-03-02;14:30;5\nUSD;VES;official;03/04/2026;;5\nUSD;VES;typo;2026-03-05;;5\nUSD;VES\nUSD;VES;official;2026-03-01;;7\n";

        var failed = await ImportAsync(Bad, dryRun: false);
        failed.Saved.ShouldBeFalse();
        failed.Errors.Select(e => (e.Line, e.Code)).ShouldBe(
        [
            (4, "currencies.import.number_invalid"), (5, "currencies.currency.not_enabled"), (6, "currencies.rate.opposite_exists"),
            (7, "currencies.import.duplicated"), (8, "currencies.import.date_invalid"), (9, "currencies.rate_type.not_found"),
            (10, "currencies.import.columns_invalid"), (11, "currencies.import.duplicated"),
        ]);
        (await ImportAsync(Good, dryRun: true)).ShouldSatisfyAllConditions(r => r.Saved.ShouldBeFalse(), r => r.Created.ShouldBe(1), r => r.Errors.ShouldBeEmpty());
        (await ListAsync()).Count.ShouldBe(1, "Comprobar no guarda.");

        var saved = await ImportAsync(Good, dryRun: false);
        (saved.Saved, saved.Created, saved.Unchanged).ShouldBe((true, 1, 1));
        (await ListAsync()).Select(r => (r.Rate, r.ValueTime)).ShouldBe(
            [(936.0000000001m, new TimeOnly(14, 30)), (935.4819m, TimeOnly.MinValue)]);
        (await ImportAsync("a,b\n1,2", dryRun: true)).Errors.Single().Code.ShouldBe("currencies.import.header_invalid");
        (await ImportAsync("from;to;type;date;time;rate\nUSD;VES;official;2026-03-01;;7\n", dryRun: true))
            .Errors.Single().Code.ShouldBe("currencies.rate.already_exists");
    }

    [Fact]
    public async Task Currencies_and_rate_types_are_configured_and_detect_simultaneous_changes()
    {
        var list = await GetAsync<CurrencyListResponse>(CurrenciesEndpoints.Route);
        list.Items.Select(c => c.Code).ShouldBe(["CLP", "USD", "VES"]);
        list.Catalog.Single(c => c.Code == "KWD").DecimalPlaces.ShouldBe(3);
        var usd = list.Items.Single(c => c.Code == "USD");

        var route = $"{CurrenciesEndpoints.Route}/USD";
        var changed = await OkAsync<CurrencyResponse>("PUT", route, new { decimalPlaces = 0, rounding = "down", isActive = true, rowVersion = usd.RowVersion });
        (changed.DecimalPlaces, changed.Rounding).ShouldBe((0, "down"));
        (await CodeAsync("PUT", route, HttpStatusCode.Conflict, new { rounding = "down", isActive = true, rowVersion = usd.RowVersion }))
            .ShouldBe("concurrency.conflict");
        (await CodeAsync("PUT", route, HttpStatusCode.Conflict, new { rounding = "down", isActive = true })).ShouldBe("concurrency.conflict");
        (await CodeAsync("PUT", $"{CurrenciesEndpoints.Route}/XXX", HttpStatusCode.NotFound, new { rounding = "down", isActive = true }))
            .ShouldBe("currencies.currency.not_found");

        var custom = await OkAsync<RateTypeResponse>("PUT", $"{CurrenciesEndpoints.RateTypesRoute}/agreed", new { name = "Pactada" });
        custom.Name.ShouldBe("Pactada");
        (await GetAsync<RateTypeListResponse>(CurrenciesEndpoints.RateTypesRoute)).Items.Select(t => t.Code)
            .ShouldBe(["official", "commercial", "internal", "agreed"]);
        (await CodeAsync("PUT", $"{CurrenciesEndpoints.RateTypesRoute}/official", HttpStatusCode.NotFound, new { providerCode = "typo" }))
            .ShouldBe("currencies.provider.not_found");
    }

    [Fact]
    public async Task The_basic_plan_allows_one_currency_and_no_rates()
    {
        using var client = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "entrepreneur"), administrator: true));
        await EnableAsync(client, "COP");

        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(client, "PUT", $"{CurrenciesEndpoints.Route}/USD", new { rounding = "half_up", isActive = true }),
            HttpStatusCode.Forbidden,
            "currencies.currency.multi_currency_required");
        (await AccessTestData.SendAsync(client, "GET", CurrenciesEndpoints.RatesRoute)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await AccessTestData.SendAsync(client, "POST", CurrenciesEndpoints.RatesRoute, Rate("1"))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read_nor_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));

        foreach (var (method, route) in EveryEndpoint(Guid.NewGuid()))
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(member, method, route), HttpStatusCode.Forbidden, Denied);
        }
    }

    [Fact]
    public async Task Whoever_reads_rates_cannot_write_them()
    {
        var reader = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        var role = await AccessTestData.CreateRoleAsync(_client, "Consulta de tasas", [CurrenciesPermissions.RatesRead]);
        await AccessTestData.AssignAsync(_client, reader.Id, role.Id);
        using var client = _api.ClientFor(reader);

        (await AccessTestData.SendAsync(client, "GET", CurrenciesEndpoints.RatesRoute)).StatusCode.ShouldBe(HttpStatusCode.OK);
        // Sin ver la configuración, pero con las monedas que necesita para filtrar.
        var types = await AccessTestData.SendAsync(client, "GET", CurrenciesEndpoints.RateTypesRoute);
        (await types.Content.ReadFromJsonAsync<RateTypeListResponse>(TestContext.Current.CancellationToken))!.Currencies.ShouldBe(["CLP", "USD", "VES"]);
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(client, "GET", CurrenciesEndpoints.Route), HttpStatusCode.Forbidden, Denied);
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(client, "POST", CurrenciesEndpoints.RatesRoute, Rate("1")), HttpStatusCode.Forbidden, Denied);
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_changes_anything()
    {
        var rate = await RegisterAsync("5");
        await OkAsync<RateTypeResponse>("PUT", $"{CurrenciesEndpoints.RateTypesRoute}/agreed", new { name = "Pactada" });
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));

        foreach (var (method, action, body) in new (string, string, object?)[]
                 {
                     ("GET", "history", null),
                     ("GET", "documents", null),
                     ("POST", "correction", new { rate = "1", reason = "x" }),
                     ("POST", "annulment", new { reason = "x" }),
                 })
        {
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(intruder, method, $"{RateRoute(rate.Id)}/{action}", body), HttpStatusCode.NotFound, "currencies.rate.not_found");
        }

        (await intruder.GetFromJsonAsync<CursorPage<ExchangeRateResponse>>(CurrenciesEndpoints.RatesRoute, Ct))!.Items.ShouldBeEmpty();
        (await intruder.GetFromJsonAsync<CurrencyListResponse>(CurrenciesEndpoints.Route, Ct))!.Items.ShouldBeEmpty();
        (await intruder.GetFromJsonAsync<RateTypeListResponse>(CurrenciesEndpoints.RateTypesRoute, Ct))!.Items.Count.ShouldBe(3);
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(intruder, "POST", CurrenciesEndpoints.ConversionRoute, Conversion("2026-03-02", null)),
            HttpStatusCode.UnprocessableEntity,
            "currencies.rate.not_available");
        (await ListAsync()).Single().Id.ShouldBe(rate.Id);
    }

    private static IEnumerable<(string Method, string Route)> EveryEndpoint(Guid id) =>
    [
        ("GET", CurrenciesEndpoints.Route),
        ("PUT", CurrenciesEndpoints.Route + "/USD"),
        ("GET", CurrenciesEndpoints.RateTypesRoute),
        ("PUT", CurrenciesEndpoints.RateTypesRoute + "/official"),
        ("POST", CurrenciesEndpoints.ConversionRoute),
        ("GET", CurrenciesEndpoints.RatesRoute),
        ("POST", CurrenciesEndpoints.RatesRoute),
        ("POST", CurrenciesEndpoints.RatesRoute + "/import"),
        ("GET", RateRoute(id) + "/history"),
        ("GET", RateRoute(id) + "/documents"),
        ("POST", RateRoute(id) + "/correction"),
        ("POST", RateRoute(id) + "/annulment"),
    ];

    private static string RateRoute(Guid id) => $"{CurrenciesEndpoints.RatesRoute}/{id}";

    private static object Rate(string rate, string date = "2026-03-02", string time = "00:00:00", string from = "USD", string to = "VES") =>
        new { from, to, rateType = "official", valueDate = date, valueTime = time, rate };

    private static object Conversion(string date, string? time, string amount = "1") =>
        new { amount, from = "USD", to = "VES", date, time, rateType = "official" };

    private static async Task EnableAsync(HttpClient client, string code)
    {
        using var response = await AccessTestData.SendAsync(client, "PUT", $"{CurrenciesEndpoints.Route}/{code}", new { rounding = "half_up", isActive = true });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private Task<ExchangeRateResponse> RegisterAsync(string rate, string date = "2026-03-02", string time = "00:00:00") =>
        OkAsync<ExchangeRateResponse>("POST", CurrenciesEndpoints.RatesRoute, Rate(rate, date, time), HttpStatusCode.Created);

    private Task<ConversionResponse> ConvertAsync(string date, string? time, string amount = "1") =>
        OkAsync<ConversionResponse>("POST", CurrenciesEndpoints.ConversionRoute, Conversion(date, time, amount));

    private Task<ImportRatesResponse> ImportAsync(string content, bool dryRun) =>
        OkAsync<ImportRatesResponse>("POST", CurrenciesEndpoints.RatesRoute + "/import", new { content, decimalSeparator = ",", dryRun });

    private async Task<IReadOnlyList<ExchangeRateResponse>> ListAsync() =>
        (await GetAsync<CursorPage<ExchangeRateResponse>>(CurrenciesEndpoints.RatesRoute)).Items;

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
}
