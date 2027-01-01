using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Rules;
using Erp.Modules.Rules.Contracts;
using Erp.Modules.Rules.Endpoints;
using static Erp.IntegrationTests.Rules.RuleTestData;

namespace Erp.IntegrationTests.Rules;

/// <summary>La API de reglas con Erp.Api y PostgreSQL reales.</summary>
public sealed class RulesApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string NotFound = "rules.rule_set.not_found";

    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture, configure: services => services.AddRuleDefinitions(ModuleName, Definition));
        _admin = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true, name: "Ana");
        _client = _api.ClientFor(_admin);
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task A_set_is_created_simulated_published_and_changed_in_a_new_version()
    {
        var first = await CreateSetAsync();
        first = await AddRuleAsync(first, "a", level: 1);
        var simulation = await SimulateAsync(first.Id, 150);
        (simulation.PublishedVersion, simulation.Cases[0].Changed, simulation.Cases[0].Differences.Single().Kind).ShouldBe((null, true, "added"));

        first = await PublishAsync(first, "Primera versión");
        (first.Status, first.Version, first.PublishedBy, first.PublishReason).ShouldBe(("published", 1, "Ana Prueba", "Primera versión"));
        _api.Published.Events.OfType<RuleSetPublished>().ShouldBe([new RuleSetPublished(first.Id, Code, 1)]);

        var second = await OkAsync<RuleSetVersionResponse>("POST", $"{RulesEndpoints.SetsRoute}/{Code}/draft", status: HttpStatusCode.Created);
        (second.Version, second.Status, second.Rules.Single().Code).ShouldBe((2, "draft", "a"));
        second = await OkAsync<RuleSetVersionResponse>(
            "PUT", $"{VersionRoute(second.Id)}/rules/{second.Rules[0].Id}", Rule("a", level: 2, second.RowVersion));
        var change = (await SimulateAsync(second.Id, 150)).Cases.Single();
        change.Differences.Single().Kind.ShouldBe("outcome_changed");
        change.Differences[0].Before!.Value.GetProperty("level").GetString().ShouldBe("1");
        change.Differences[0].After!.Value.GetProperty("level").GetString().ShouldBe("2");
        (await SimulateAsync(second.Id, 50)).Cases.Single().Changed.ShouldBeFalse();
        await PublishAsync(second, "Sube el nivel");

        var history = await GetAsync<CursorPage<RuleSetVersionSummaryResponse>>($"{RulesEndpoints.SetsRoute}/{Code}/versions");
        history.Items.Select(v => (v.Version, v.PublishReason, v.PublishedBy)).ShouldBe(
            [(2, "Sube el nivel", "Ana Prueba"), (1, "Primera versión", "Ana Prueba")]);
        (await GetAsync<RuleSetVersionResponse>(VersionRoute(first.Id)))
            .Rules[0].Outcome.GetProperty("level").GetString().ShouldBe("1", "La versión anterior no cambia.");
    }

    [Fact]
    public async Task The_simulation_explains_every_rule()
    {
        var draft = await AddRuleAsync(await CreateSetAsync(), "a", level: 1);
        draft = await AddRuleAsync(draft, "b", level: 2, priority: 20);

        var rules = (await SimulateAsync(draft.Id, 150)).Cases.Single().Draft.Rules;

        rules.Select(r => (r.Code, r.Status)).ShouldBe([("a", "applied"), ("b", "excluded")]);
        var condition = rules[0].Condition.ShouldNotBeNull();
        (condition.Operator, condition.Attribute, condition.Passed).ShouldBe(("gt", "document.total", true));
        rules[1].Outcome.ShouldBeNull();
    }

    [Fact]
    public async Task Numbers_keep_every_decimal_when_a_rule_is_read_and_saved_again()
    {
        const string Exact = "123456789012345.6789";
        var draft = await CreateSetAsync();
        draft = await OkAsync<RuleSetVersionResponse>("POST", VersionRoute(draft.Id) + "/rules", Rule("a", 1, draft.RowVersion, minimum: Exact));

        var read = draft.Rules.Single();
        read.Condition!.Value.GetProperty("value").GetString().ShouldBe(Exact);
        draft = await OkAsync<RuleSetVersionResponse>("PUT", $"{VersionRoute(draft.Id)}/rules/{read.Id}", new
        {
            read.Code, read.Priority, read.Combination, read.ValidFrom, read.Condition, read.Outcome, draft.RowVersion,
        });

        draft.Rules.Single().Condition!.Value.GetProperty("value").GetString().ShouldBe(Exact);
        draft.Rules.Single().Outcome.GetProperty("level").GetString().ShouldBe("1");
    }

    [Fact]
    public async Task A_case_that_cannot_be_evaluated_says_why_without_failing_the_others()
    {
        await OkAsync<ValueUnitResponse>(
            "POST", ValueUnitEndpoints.Route, new { code = "REF", validFrom = "2026-01-01", validTo = "2026-12-31", value = 50 }, HttpStatusCode.Created);
        var draft = await CreateSetAsync();
        draft = await OkAsync<RuleSetVersionResponse>(
            "POST", VersionRoute(draft.Id) + "/rules", Rule("a", level: 1, draft.RowVersion, minimum: new { units = 2, of = "REF" }));

        var simulation = await OkAsync<SimulationResponse>("POST", VersionRoute(draft.Id) + "/simulation", new
        {
            cases = new object[]
            {
                new { name = "2026", date = "2026-06-15", context = new Dictionary<string, object> { ["document.total"] = "150.00" } },
                new { name = "2027", date = "2027-06-15", context = new Dictionary<string, object> { ["document.total"] = 150 } },
            },
        });

        simulation.Cases[0].Draft.Rules.Single().Status.ShouldBe("applied");
        simulation.Cases[1].Draft.Error!.Code.ShouldBe("rules.value_unit.not_available");
    }

    [Fact]
    public async Task Definitions_tell_what_a_condition_can_use()
    {
        var definition = (await GetAsync<RuleDefinitionListResponse>(RulesEndpoints.DefinitionsRoute)).Items
            .Single(d => d.Key == Definition.Key);

        definition.Attributes.Select(a => (a.Key, a.Kind)).ShouldBe([("document.total", "number")]);
        definition.Outcome.Select(o => (o.Key, o.Required)).ShouldBe([("level", true)]);
    }

    [Fact]
    public async Task The_list_shows_each_set_once_with_its_latest_version_and_is_paged()
    {
        var published = await PublishAsync(await AddRuleAsync(await CreateSetAsync("sample.b", "Compras 50%"), "a", 1), "Alta");
        var draft = await OkAsync<RuleSetVersionResponse>("POST", $"{RulesEndpoints.SetsRoute}/sample.b/draft", status: HttpStatusCode.Created);
        await CreateSetAsync("sample.a");
        await CreateSetAsync("sample.c");

        var page = await GetAsync<CursorPage<RuleSetSummaryResponse>>(RulesEndpoints.SetsRoute + "?limit=2");
        page.Items.Select(s => (s.Code, s.PublishedVersion, s.DraftVersion)).ShouldBe([("sample.a", null, 1), ("sample.b", 1, 2)]);
        page.Items[1].LatestVersionId.ShouldBe(draft.Id);
        (await GetAsync<CursorPage<RuleSetSummaryResponse>>($"{RulesEndpoints.SetsRoute}?limit=2&cursor={page.NextCursor}"))
            .Items.Select(s => s.Code).ShouldBe(["sample.c"]);

        (await GetAsync<CursorPage<RuleSetSummaryResponse>>(RulesEndpoints.SetsRoute + "?search=50%25"))
            .Items.Select(s => s.Code).ShouldBe(["sample.b"], "«%» se busca tal cual, no como comodín.");
        published.Id.ShouldNotBe(draft.Id);
    }

    [Fact]
    public async Task Invalid_rules_say_where_the_problem_is()
    {
        var draft = await CreateSetAsync();
        var route = VersionRoute(draft.Id) + "/rules";

        var problem = await FailAsync("POST", route, HttpStatusCode.BadRequest, Rule("a", 1, draft.RowVersion, attribute: "document.typo"));
        problem.GetProperty("code").GetString().ShouldBe("rules.attribute.not_registered");
        problem.GetProperty("args").GetProperty("attribute").GetString().ShouldBe("document.typo");
        problem.GetProperty("args").GetProperty("path").GetString().ShouldBe("$");

        (await CodeAsync("POST", route, HttpStatusCode.BadRequest, Rule("a", 1, draft.RowVersion, minimum: new { units = 2, of = "NONE" })))
            .ShouldBe("rules.value_unit.unknown");
        (await FailAsync("POST", route, HttpStatusCode.BadRequest, new { })).GetProperty("errors").EnumerateObject().Select(e => e.Name)
            .ShouldBe(["code", "priority", "combination", "validFrom", "outcome", "rowVersion"], ignoreOrder: true);
        (await CodeAsync("POST", RulesEndpoints.SetsRoute, HttpStatusCode.NotFound, new { code = "x", name = "X", definitionKey = "sample.typo" }))
            .ShouldBe("rules.definition.not_found");
    }

    [Fact]
    public async Task Writing_over_an_outdated_draft_is_a_conflict()
    {
        var seen = await CreateSetAsync();
        var current = await AddRuleAsync(seen, "a", level: 1);

        foreach (var (method, route, body) in new (string, string, object?)[]
                 {
                     ("PUT", VersionRoute(seen.Id), new { name = "Otro", rowVersion = seen.RowVersion }),
                     ("POST", VersionRoute(seen.Id) + "/rules", Rule("b", 1, seen.RowVersion)),
                     ("PUT", $"{VersionRoute(seen.Id)}/rules/{current.Rules[0].Id}", Rule("a", 9, seen.RowVersion)),
                     ("DELETE", $"{VersionRoute(seen.Id)}/rules/{current.Rules[0].Id}?rowVersion={seen.RowVersion}", null),
                     ("POST", VersionRoute(seen.Id) + "/publication", new { reason = "Alta", rowVersion = seen.RowVersion }),
                     ("DELETE", $"{VersionRoute(seen.Id)}?rowVersion={seen.RowVersion}", null),
                 })
        {
            (await CodeAsync(method, route, HttpStatusCode.Conflict, body)).ShouldBe("concurrency.conflict", $"{method} {route}");
        }

        (await GetAsync<RuleSetVersionResponse>(VersionRoute(seen.Id))).RowVersion.ShouldBe(current.RowVersion);
    }

    [Fact]
    public async Task A_published_version_cannot_be_changed_nor_discarded()
    {
        var published = await PublishAsync(await AddRuleAsync(await CreateSetAsync(), "a", level: 1), "Alta");
        const string Immutable = "rules.rule_set.immutable";

        (await CodeAsync("POST", VersionRoute(published.Id) + "/rules", HttpStatusCode.Conflict, Rule("b", 1, published.RowVersion))).ShouldBe(Immutable);
        (await CodeAsync("PUT", VersionRoute(published.Id), HttpStatusCode.Conflict, new { name = "Otro", rowVersion = published.RowVersion }))
            .ShouldBe(Immutable);
        (await CodeAsync("DELETE", $"{VersionRoute(published.Id)}?rowVersion={published.RowVersion}", HttpStatusCode.Conflict)).ShouldBe(Immutable);
    }

    [Fact]
    public async Task A_draft_can_be_discarded_and_started_again()
    {
        await PublishAsync(await AddRuleAsync(await CreateSetAsync(), "a", level: 1), "Alta");
        var route = $"{RulesEndpoints.SetsRoute}/{Code}/draft";
        var draft = await OkAsync<RuleSetVersionResponse>("POST", route, status: HttpStatusCode.Created);
        (await CodeAsync("POST", route, HttpStatusCode.Conflict)).ShouldBe("rules.rule_set.already_exists");

        (await SendAsync("DELETE", $"{VersionRoute(draft.Id)}?rowVersion={draft.RowVersion}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await OkAsync<RuleSetVersionResponse>("POST", route, status: HttpStatusCode.Created)).Version.ShouldBe(2);
        (await CodeAsync("POST", $"{RulesEndpoints.SetsRoute}/unknown/draft", HttpStatusCode.NotFound)).ShouldBe(NotFound);
    }

    [Fact]
    public async Task Repeating_a_publication_with_the_same_key_returns_the_same_answer()
    {
        var draft = await AddRuleAsync(await CreateSetAsync(), "a", level: 1);
        using var client = _api.ClientFor(_admin);
        client.DefaultRequestHeaders.Add(IdempotencyEndpointExtensions.HeaderName, "publicar-1");
        var body = new { reason = "Alta", rowVersion = draft.RowVersion };

        var first = await AccessTestData.SendAsync(client, "POST", VersionRoute(draft.Id) + "/publication", body);
        var second = await AccessTestData.SendAsync(client, "POST", VersionRoute(draft.Id) + "/publication", body);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.Headers.Contains(IdempotencyEndpointExtensions.ReplayedHeaderName).ShouldBeTrue();
        _api.Published.Events.OfType<RuleSetPublished>().Count().ShouldBe(1);
    }

    [Fact]
    public async Task Value_units_are_listed_corrected_and_removed()
    {
        var unit = await CreateUnitAsync("2026-01-01", "2026-12-31", 100.12345678m);
        (await CodeAsync("POST", ValueUnitEndpoints.Route, HttpStatusCode.BadRequest, Unit("2026-12-31", null, 1))).ShouldBe("rules.value_unit.overlap");
        await CreateUnitAsync("2027-01-01", null, 110);

        var changed = await OkAsync<ValueUnitResponse>("PUT", $"{ValueUnitEndpoints.Route}/{unit.Id}", new
        {
            validFrom = "2026-01-01", validTo = "2026-12-31", value = 101, rowVersion = unit.RowVersion,
        });
        (await CodeAsync("DELETE", $"{ValueUnitEndpoints.Route}/{unit.Id}?rowVersion={unit.RowVersion}", HttpStatusCode.Conflict))
            .ShouldBe("concurrency.conflict");
        (await GetAsync<CursorPage<ValueUnitResponse>>(ValueUnitEndpoints.Route)).Items.Select(u => (u.Value, u.ValidTo))
            .ShouldBe([(101m, new DateOnly(2026, 12, 31)), (110m, null)]);

        (await SendAsync("DELETE", $"{ValueUnitEndpoints.Route}/{unit.Id}?rowVersion={changed.RowVersion}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await GetAsync<CursorPage<ValueUnitResponse>>(ValueUnitEndpoints.Route + "?search=ref")).Items.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_unit_can_be_linked_to_a_rate_and_become_fixed_again()
    {
        var unit = await OkAsync<ValueUnitResponse>("POST", ValueUnitEndpoints.Route, Linked("EUR", "official"), HttpStatusCode.Created);
        (unit.Value, unit.RateCurrency, unit.RateType).ShouldBe((1m, "EUR", "official"));
        (await GetAsync<CursorPage<ValueUnitResponse>>(ValueUnitEndpoints.Route)).Items.ShouldBe([unit]);

        foreach (var wrong in new[] { Linked("EUR", null), Linked(null, "official"), Linked("euro", "official") })
        {
            (await CodeAsync("POST", ValueUnitEndpoints.Route, HttpStatusCode.BadRequest, wrong)).ShouldBe("rules.value_unit.invalid");
        }

        var changed = await OkAsync<ValueUnitResponse>(
            "PUT", $"{ValueUnitEndpoints.Route}/{unit.Id}", new { validFrom = "2026-01-01", value = 5, rowVersion = unit.RowVersion });
        (changed.Value, changed.RateCurrency, changed.RateType).ShouldBe((5m, null, null));

        static object Linked(string? currency, string? type) =>
            new { code = "IDX", validFrom = "2026-01-01", value = 1, rateCurrency = currency, rateType = type };
    }

    [Fact]
    public async Task Rules_that_do_not_keep_the_value_refuse_a_linked_unit_and_a_simulation_assumes_it()
    {
        await OkAsync<ValueUnitResponse>(
            "POST", ValueUnitEndpoints.Route, new { code = "IDX", validFrom = "2026-01-01", value = 1, rateCurrency = "EUR", rateType = "official" },
            HttpStatusCode.Created);
        var minimum = new { units = 2, of = "IDX" };
        var other = await CreateSetAsync();
        (await CodeAsync("POST", VersionRoute(other.Id) + "/rules", HttpStatusCode.BadRequest, Rule("a", 1, other.RowVersion, minimum: minimum)))
            .ShouldBe("rules.value_unit.rate_not_supported");

        var taxes = await OkAsync<RuleSetVersionResponse>(
            "POST", RulesEndpoints.SetsRoute, new { code = "sample.taxes", name = "Impuestos", definitionKey = "documents.taxes" }, HttpStatusCode.Created);
        await OkAsync<RuleSetVersionResponse>("POST", VersionRoute(taxes.Id) + "/rules", new
        {
            code = "held",
            priority = 10,
            combination = "cumulative",
            validFrom = "2026-01-01",
            condition = new { op = "gt", attribute = "withholding.base_amount", value = minimum },
            outcome = new Dictionary<string, object>
            {
                ["tax.code"] = "HELD", ["tax.rate"] = 5, ["tax.withholding"] = true, ["tax.base_deduction"] = 2, ["tax.base_deduction_unit"] = "IDX",
            },
            rowVersion = taxes.RowVersion,
        });

        var context = new Dictionary<string, object> { ["withholding.base_amount"] = 100 };
        var simulation = await OkAsync<SimulationResponse>("POST", VersionRoute(taxes.Id) + "/simulation", new
        {
            cases = new object[]
            {
                new { name = "Sin valor", date = "2026-06-15", context },
                new { name = "Con valor", date = "2026-06-15", context, unitValues = new Dictionary<string, decimal> { ["IDX"] = 40 } },
            },
        });

        simulation.Cases[0].Draft.Error!.Code.ShouldBe("rules.value_unit.rate_missing");
        simulation.Cases[1].Draft.Rules.Single().Outcome!.Value.GetProperty("tax.base_deduction").GetString().ShouldBe("80");
    }

    [Fact]
    public async Task Simultaneous_overlapping_units_leave_only_one()
    {
        // Fechas de inicio distintas: el índice único por fecha no las detecta.
        var responses = await Task.WhenAll(Enumerable.Range(1, 6).Select(i =>
            SendAsync("POST", ValueUnitEndpoints.Route, Unit($"2026-01-0{i}", null, i))));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest).ShouldBe(5);
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read_nor_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));

        foreach (var (method, route) in EveryEndpoint(Guid.NewGuid()))
        {
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(member, method, route), HttpStatusCode.Forbidden, "auth.permission_denied");
        }
    }

    [Fact]
    public async Task Whoever_edits_rules_needs_another_permission_to_publish_them()
    {
        var editor = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        var role = await AccessTestData.CreateRoleAsync(_client, "Editor de reglas", [RulesPermissions.SetsRead, RulesPermissions.SetsManage]);
        await AccessTestData.AssignAsync(_client, editor.Id, role.Id);
        using var client = _api.ClientFor(editor);
        var draft = await CreateSetAsync();

        var added = await AccessTestData.SendAsync(client, "POST", VersionRoute(draft.Id) + "/rules", Rule("a", 1, draft.RowVersion));
        added.StatusCode.ShouldBe(HttpStatusCode.OK);
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(client, "POST", VersionRoute(draft.Id) + "/publication", new { reason = "Alta", rowVersion = 1 }),
            HttpStatusCode.Forbidden,
            "auth.permission_denied");
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_changes_anything()
    {
        var draft = await AddRuleAsync(await CreateSetAsync(), "a", level: 1);
        var unit = await CreateUnitAsync("2026-01-01", null, 100);
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true));
        var version = VersionRoute(draft.Id);

        foreach (var (method, route, body, code) in new (string, string, object?, string)[]
                 {
                     ("GET", version, null, NotFound),
                     ("PUT", version, new { name = "X", rowVersion = draft.RowVersion }, NotFound),
                     ("DELETE", $"{version}?rowVersion={draft.RowVersion}", null, NotFound),
                     ("POST", version + "/rules", Rule("b", 1, draft.RowVersion), NotFound),
                     ("PUT", $"{version}/rules/{draft.Rules[0].Id}", Rule("a", 9, draft.RowVersion), NotFound),
                     ("DELETE", $"{version}/rules/{draft.Rules[0].Id}?rowVersion={draft.RowVersion}", null, NotFound),
                     ("POST", version + "/simulation", Cases(1), NotFound),
                     ("POST", version + "/publication", new { reason = "X", rowVersion = draft.RowVersion }, NotFound),
                     ("POST", $"{RulesEndpoints.SetsRoute}/{Code}/draft", null, NotFound),
                     ("PUT", $"{ValueUnitEndpoints.Route}/{unit.Id}",
                         new { validFrom = "2026-01-01", value = 1, rowVersion = unit.RowVersion }, "rules.value_unit.not_found"),
                     ("DELETE", $"{ValueUnitEndpoints.Route}/{unit.Id}?rowVersion={unit.RowVersion}", null, "rules.value_unit.not_found"),
                 })
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(intruder, method, route, body), HttpStatusCode.NotFound, code);
        }

        (await intruder.GetFromJsonAsync<CursorPage<RuleSetSummaryResponse>>(RulesEndpoints.SetsRoute, Ct))!.Items.ShouldBeEmpty();
        (await intruder.GetFromJsonAsync<CursorPage<RuleSetVersionSummaryResponse>>($"{RulesEndpoints.SetsRoute}/{Code}/versions", Ct))!
            .Items.ShouldBeEmpty();
        (await intruder.GetFromJsonAsync<CursorPage<ValueUnitResponse>>(ValueUnitEndpoints.Route, Ct))!.Items.ShouldBeEmpty();
        (await GetAsync<RuleSetVersionResponse>(version)).RowVersion.ShouldBe(draft.RowVersion, "Nada cambió.");
    }

    private static IEnumerable<(string Method, string Route)> EveryEndpoint(Guid id) =>
    [
        ("GET", RulesEndpoints.DefinitionsRoute),
        ("GET", RulesEndpoints.SetsRoute),
        ("POST", RulesEndpoints.SetsRoute),
        ("GET", $"{RulesEndpoints.SetsRoute}/{Code}/versions"),
        ("POST", $"{RulesEndpoints.SetsRoute}/{Code}/draft"),
        ("GET", VersionRoute(id)),
        ("PUT", VersionRoute(id)),
        ("DELETE", VersionRoute(id) + "?rowVersion=1"),
        ("POST", VersionRoute(id) + "/rules"),
        ("PUT", $"{VersionRoute(id)}/rules/{id}"),
        ("DELETE", $"{VersionRoute(id)}/rules/{id}?rowVersion=1"),
        ("POST", VersionRoute(id) + "/simulation"),
        ("POST", VersionRoute(id) + "/publication"),
        ("GET", ValueUnitEndpoints.Route),
        ("POST", ValueUnitEndpoints.Route),
        ("PUT", $"{ValueUnitEndpoints.Route}/{id}"),
        ("DELETE", $"{ValueUnitEndpoints.Route}/{id}?rowVersion=1"),
    ];

    private static string VersionRoute(Guid id) => $"{RulesEndpoints.VersionsRoute}/{id}";

    private static object Rule(
        string code, decimal level, uint rowVersion, int priority = 10, string attribute = "document.total", object? minimum = null) => new
        {
            code,
            priority,
            combination = "exclusive",
            validFrom = "2026-01-01",
            condition = new { op = "gt", attribute, value = minimum ?? 100 },
            outcome = new { level },
            rowVersion,
        };

    private static object Unit(string validFrom, string? validTo, decimal value) => new { code = "REF", validFrom, validTo, value };

    private static object Cases(decimal total) => new
    {
        cases = new[] { new { name = "Caso", date = "2026-06-15", context = new Dictionary<string, object> { ["document.total"] = total } } },
    };

    private Task<HttpResponseMessage> SendAsync(string method, string route, object? body = null) =>
        AccessTestData.SendAsync(_client, method, route, body);

    private async Task<T> GetAsync<T>(string route) => (await _client.GetFromJsonAsync<T>(route, Ct))!;

    private async Task<T> OkAsync<T>(string method, string route, object? body = null, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await SendAsync(method, route, body);
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<JsonElement> FailAsync(string method, string route, HttpStatusCode status, object? body = null)
    {
        using var response = await SendAsync(method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, $"{method} {route}: {text}");
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body = null) =>
        (await FailAsync(method, route, status, body)).GetProperty("code").GetString()!;

    private Task<RuleSetVersionResponse> CreateSetAsync(string code = Code, string name = "Conjunto de prueba") =>
        OkAsync<RuleSetVersionResponse>(
            "POST", RulesEndpoints.SetsRoute, new { code, name, definitionKey = Definition.Key }, HttpStatusCode.Created);

    private Task<RuleSetVersionResponse> AddRuleAsync(RuleSetVersionResponse draft, string code, decimal level, int priority = 10) =>
        OkAsync<RuleSetVersionResponse>("POST", VersionRoute(draft.Id) + "/rules", Rule(code, level, draft.RowVersion, priority));

    private Task<RuleSetVersionResponse> PublishAsync(RuleSetVersionResponse draft, string reason) =>
        OkAsync<RuleSetVersionResponse>("POST", VersionRoute(draft.Id) + "/publication", new { reason, rowVersion = draft.RowVersion });

    private Task<SimulationResponse> SimulateAsync(Guid id, decimal total) =>
        OkAsync<SimulationResponse>("POST", VersionRoute(id) + "/simulation", Cases(total));

    private Task<ValueUnitResponse> CreateUnitAsync(string validFrom, string? validTo, decimal value) =>
        OkAsync<ValueUnitResponse>("POST", ValueUnitEndpoints.Route, Unit(validFrom, validTo, value), HttpStatusCode.Created);
}
