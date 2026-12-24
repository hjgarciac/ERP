using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Erp.Documents.Issuing;
using Erp.IntegrationTests.Identity;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Localization;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Domain;
using Microsoft.Extensions.DependencyInjection;
using static Erp.LocalizationConformance.FiscalWorkerSteps;

namespace Erp.LocalizationConformance;

/// <summary>
/// La conexión fiscal y la bandeja de documentos electrónicos por la Api, como las usan las pantallas: qué muestran, a quién se lo
/// niegan y qué no sale nunca.
/// </summary>
public sealed class FiscalApiTests(ConformanceApi api)
{
    private const string Documents = "/api/v1/localization/fiscal/documents";
    private const string Secret = "valor-secreto-de-la-prueba";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_user_connects_the_company_issues_an_invoice_and_sees_it_validated_and_marked_as_simulated()
    {
        using var company = await CompanyAsync();
        var listed = await company.SendAsync("GET", Connections(company), null);
        var provider = listed.GetProperty("providers").EnumerateArray().Single();
        (Text(provider, "code"), Text(provider, "name")).ShouldBe(("simulated", "Simulador (sin validez fiscal)"));
        provider.GetProperty("environments").EnumerateArray().Select(e => e.GetString()).ShouldBe(["simulated"]);
        provider.GetProperty("fields")[0].GetProperty("options")[1].GetProperty("name").GetString().ShouldBe("Rechaza");

        await ConnectAsync(company, "accept");
        var invoice = await IssueAsync(company);

        var row = (await ListAsync(company.Client)).ShouldHaveSingleItem();
        (Text(row, "status"), Text(row, "providerName"), Text(row, "environment"), row.GetProperty("simulated").GetBoolean())
            .ShouldBe(("accepted", "Simulador (sin validez fiscal)", "simulated", true));
        (row.GetProperty("documentId").GetGuid(), row.GetProperty("branchId").GetGuid(), row.GetProperty("canResend").GetBoolean())
            .ShouldBe((invoice.Id, company.Branch, false));

        var detail = await company.SendAsync("GET", $"{Documents}/{Text(row, "id")}", null);
        var round = detail.GetProperty("rounds").EnumerateArray().Single();
        (round.GetProperty("attempts").GetInt32(), round.GetProperty("hasContent").GetBoolean()).ShouldBe((1, true));
        Text(round, "trackingId").ShouldStartWith("SIMULADO-");

        using var file = await company.Client.GetAsync($"{Documents}/{Text(row, "id")}/content", Ct);
        file.StatusCode.ShouldBe(HttpStatusCode.OK);
        file.Content.Headers.ContentDisposition!.FileName!.Trim('"').ShouldBe($"SIMULADO-{Text(row, "number")}.json");
        (await file.Content.ReadAsByteArrayAsync(Ct)).ShouldNotBeEmpty();
    }

    [Fact]
    public async Task The_texts_of_the_package_come_in_the_language_of_the_user()
    {
        using var company = await CompanyAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, Connections(company));
        request.Headers.AcceptLanguage.ParseAdd("en-US");
        using var response = await company.Client.SendAsync(request, Ct);
        var provider = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("providers")[0];

        Text(provider, "name").ShouldBe("Simulator (no fiscal validity)");
        Text(provider.GetProperty("fields")[0], "name").ShouldBe("What it should answer");
    }

    [Fact]
    public async Task A_rejected_document_says_why_and_resending_it_wakes_the_worker()
    {
        using var company = await CompanyAsync();
        var connection = await ConnectAsync(company, "reject");
        var invoice = await IssueAsync(company);
        var rejected = (await ListAsync(company.Client, "status=rejected")).ShouldHaveSingleItem();
        rejected.GetProperty("messages")[0].GetString()!.ShouldContain("SIM-01");
        rejected.GetProperty("canResend").GetBoolean().ShouldBeTrue();

        await ConfigureAsync(company, connection, "accept");
        var before = api.Api.Published.Events.Count;
        await company.SendAsync("POST", $"{Documents}/{Text(rejected, "id")}/resend", new { });
        api.Api.Published.Events.Skip(before).OfType<FiscalDocumentIssued>().ShouldContain(e => e.DocumentId == invoice.Id);
        await TransmitAsync(company, invoice.Id);

        var accepted = (await ListAsync(company.Client)).ShouldHaveSingleItem("Solo la última ronda de cada documento.");
        Text(accepted, "status").ShouldBe("accepted");
        var detail = await company.SendAsync("GET", $"{Documents}/{Text(rejected, "id")}", null);
        detail.GetProperty("rounds").EnumerateArray().Select(r => (r.GetProperty("round").GetInt32(), Text(r, "status")))
            .ShouldBe([(2, "accepted"), (1, "rejected")]);
        (await company.RefusedAsync("POST", $"{Documents}/{Text(accepted, "id")}/resend", new { })).ShouldBe("localization.fiscal.not_resendable");
    }

    [Fact]
    public async Task Without_a_connection_the_inbox_says_what_is_missing()
    {
        using var company = await CompanyAsync();
        await IssueAsync(company);

        var blocked = (await ListAsync(company.Client, "status=blocked")).ShouldHaveSingleItem();
        (Text(blocked, "errorCode"), blocked.GetProperty("provider").ValueKind, blocked.GetProperty("simulated").GetBoolean())
            .ShouldBe(("localization.fiscal.connection_required", JsonValueKind.Null, false));
    }

    [Fact]
    public async Task The_inbox_filters_by_status_contingency_provider_environment_and_number_and_pages()
    {
        using var company = await CompanyAsync();
        var connection = await ConnectAsync(company, "outage");
        var waiting = await IssueAsync(company);
        await HurryAsync(company, failingForMinutes: 120);
        await RunAsync(api, company);
        await ConfigureAsync(company, connection, "accept");
        var accepted = await IssueAsync(company);

        (await IdsAsync("status=contingency")).ShouldBe([waiting.Id]);
        (await IdsAsync("status=accepted")).ShouldBe([accepted.Id]);
        (await IdsAsync($"documentId={waiting.Id}")).ShouldBe([waiting.Id]);
        (await IdsAsync($"number={NumberOf(accepted)}")).ShouldBe([accepted.Id]);
        (await IdsAsync("number=%25")).ShouldBeEmpty("El comodín se busca tal cual.");
        (await IdsAsync("provider=simulated&environment=simulated&documentType=sales.invoice")).ShouldBe([accepted.Id, waiting.Id]);
        (await IdsAsync("environment=production")).ShouldBeEmpty();
        (await IdsAsync("environment=other")).ShouldBeEmpty();
        (await IdsAsync($"companyId={Guid.NewGuid()}")).ShouldBeEmpty();
        (await IdsAsync($"branchId={company.Stock.Structure.BranchB}")).ShouldBeEmpty();

        var first = await company.SendAsync("GET", $"{Documents}?limit=1", null);
        first.GetProperty("items")[0].GetProperty("documentId").GetGuid().ShouldBe(accepted.Id);
        (await IdsAsync($"limit=1&cursor={Uri.EscapeDataString(Text(first, "nextCursor")!)}")).ShouldBe([waiting.Id]);

        async Task<IEnumerable<Guid>> IdsAsync(string query) =>
            (await ListAsync(company.Client, query)).Select(i => i.GetProperty("documentId").GetGuid());
    }

    [Fact]
    public async Task A_change_over_an_old_version_of_the_connection_is_refused()
    {
        using var company = await CompanyAsync();
        var created = await CreateAsync(company, "accept");
        var route = $"{Connections(company)}/{Text(created, "id")}";
        var version = created.GetProperty("rowVersion").GetUInt32();
        await company.SendAsync("PUT", route, new { settings = new { scenario = "reject" }, rowVersion = version });

        (await company.RefusedAsync("PUT", route, new { settings = new { scenario = "delay" }, rowVersion = version })).ShouldBe("concurrency.conflict");
    }

    [Fact]
    public async Task A_failed_test_explains_why_and_a_closed_connection_stays_closed()
    {
        using var company = await CompanyAsync();
        var created = await CreateAsync(company, "outage", minutes: "9999");
        var id = created.GetProperty("id").GetGuid();
        await company.SendAsync("POST", $"{Connections(company)}/{id}/test", new { });
        await TestConnectionAsync(api, company, id);

        var tested = (await company.SendAsync("GET", Connections(company), null)).GetProperty("connections")[0];
        Text(tested, "testErrorCode").ShouldBe("localization.co.simulator_scenario_invalid");
        Text(tested, "testErrorText")!.ShouldContain("minutos");
        (await company.RefusedAsync("POST", $"{Connections(company)}/{id}/activate", new { })).ShouldBe("localization.fiscal.connection_not_tested");

        Text(await company.SendAsync("POST", $"{Connections(company)}/{id}/close", new { }), "status").ShouldBe("closed");
        (await company.RefusedAsync("POST", $"{Connections(company)}/{id}/activate", new { })).ShouldBe("localization.fiscal.connection_closed");
    }

    [Fact]
    public async Task The_simulator_is_not_even_offered_outside_a_test_tenant()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "co");

        (await company.SendAsync("GET", Connections(company), null)).GetProperty("providers").GetArrayLength().ShouldBe(0);
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(company.Client, "POST", Connections(company), Connection("accept")),
            HttpStatusCode.Conflict,
            "localization.fiscal.simulator_not_allowed");
    }

    [Fact]
    public async Task Every_endpoint_is_denied_without_its_permission()
    {
        using var company = await CompanyAsync();
        var (connection, document) = await SampleAsync(company);
        using var stranger = await UserAsync(company);
        using var reader = await UserAsync(company, [FiscalPermissions.ConnectionRead, FiscalPermissions.DocumentRead]);

        foreach (var (method, route, body, writes) in Endpoints(company.Company, connection, document))
        {
            await ShouldBeForbiddenAsync(stranger, method, route, body);
            if (writes)
            {
                await ShouldBeForbiddenAsync(reader, method, route, body);
            }
            else
            {
                // La factura de la muestra se rechazó: no tiene archivo del proveedor ni PDF. Descargarlos se prueba con las entregas.
                using var allowed = await AccessTestData.SendAsync(reader, method, route, body);
                allowed.StatusCode.ShouldBe(
                    route.EndsWith("/receipt", StringComparison.Ordinal) || route.EndsWith("/pdf", StringComparison.Ordinal)
                        ? HttpStatusCode.NotFound
                        : HttpStatusCode.OK,
                    route);
            }
        }
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_changes_anything()
    {
        using var company = await CompanyAsync();
        using var intruder = await CompanyAsync();
        var (connection, document) = await SampleAsync(company);

        foreach (var (method, route, body, _) in Endpoints(company.Company, connection, document).Where(e => e.Route is not (Documents or $"{Documents}/providers")))
        {
            using var response = await AccessTestData.SendAsync(intruder.Client, method, route, body);
            ((int)response.StatusCode).ShouldBeOneOf([403, 404], $"{method} {route}");
        }

        // Con su propia empresa en la ruta, la conexión ajena tampoco existe.
        foreach (var (method, route, body, _) in Endpoints(intruder.Company, connection, document).Where(e => e.Route.Contains(connection.ToString(), StringComparison.Ordinal)))
        {
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(intruder.Client, method, route, body), HttpStatusCode.NotFound, "localization.fiscal.connection_not_found");
        }

        (await ListAsync(intruder.Client)).ShouldBeEmpty();
        (await intruder.SendAsync("GET", $"{Documents}/providers", null)).GetArrayLength().ShouldBe(0);
        (await intruder.SendAsync("GET", Connections(intruder), null)).GetProperty("connections").GetArrayLength().ShouldBe(0);
        (await ListAsync(company.Client)).ShouldHaveSingleItem().GetProperty("status").GetString().ShouldBe("rejected", "Nadie lo reenvió.");
    }

    [Fact]
    public async Task Each_user_sees_only_the_documents_of_their_branches_and_the_connection_of_their_company()
    {
        using var company = await CompanyAsync();
        var (connection, document) = await SampleAsync(company);
        string[] all = [FiscalPermissions.DocumentRead, FiscalPermissions.DocumentResend, FiscalPermissions.ConnectionRead, FiscalPermissions.ConnectionManage];
        using var here = await UserAsync(company, all, "branch", company.Branch);
        using var elsewhere = await UserAsync(company, all, "branch", company.Stock.Structure.BranchB);

        (await ListAsync(here)).Count.ShouldBe(1);
        (await ListAsync(elsewhere)).ShouldBeEmpty();
        (await ProvidersAsync(here)).ShouldBe(["simulated"]);
        (await ProvidersAsync(elsewhere)).ShouldBeEmpty();
        foreach (var route in new[] { $"{Documents}/{document}", $"{Documents}/{document}/content" })
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(elsewhere, "GET", route), HttpStatusCode.NotFound, "localization.fiscal.document_not_found");
        }

        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(elsewhere, "POST", $"{Documents}/{document}/resend"), HttpStatusCode.NotFound, "localization.fiscal.document_not_found");

        // La conexión es de toda la empresa: con una sucursal no alcanza.
        await ShouldBeForbiddenAsync(here, "GET", Connections(company), null);
        await ShouldBeForbiddenAsync(here, "POST", $"{Connections(company)}/{connection}/close", new { });

        // Lo transmitido antes de guardar la sucursal solo lo ve quien tiene todo el tenant.
        await company.Stock.ScalarAsync<int>("UPDATE localization.fiscal_submission SET branch_id = NULL RETURNING 1");
        (await ListAsync(here)).ShouldBeEmpty();
        (await ListAsync(company.Client)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Seeing_a_document_of_a_branch_does_not_allow_resending_it_from_another()
    {
        using var company = await CompanyAsync();
        var (_, document) = await SampleAsync(company);
        using var user = await UserAsync(
            company, [FiscalPermissions.DocumentRead], "branch", company.Branch, ([FiscalPermissions.DocumentResend], company.Stock.Structure.BranchB));

        (await ListAsync(user)).Count.ShouldBe(1);
        using var response = await AccessTestData.SendAsync(user, "POST", $"{Documents}/{document}/resend");
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task No_answer_and_no_log_ever_contains_a_credential()
    {
        using var company = await CompanyAsync();
        var (id, stored) = await company.InScopeAsync(async (services, ct) =>
        {
            var store = services.GetRequiredService<IFiscalStore>();
            var secrets = services.GetRequiredService<IFiscalSecretProtector>().Protect(new Dictionary<string, string> { ["api_key"] = Secret });
            var connection = CompanyFiscalConnection.Create(company.Company, "co", "simulated", FiscalEnvironment.Simulated, FiscalContracts.Own, "{}", secrets);
            store.Add(connection);
            await store.SaveAsync(ct);
            return (connection.Id, secrets);
        });
        var before = api.Api.Published.Events.Count;
        var version = (await company.SendAsync("GET", Connections(company), null)).GetProperty("connections")[0].GetProperty("rowVersion").GetUInt32();
        var secretBody = new Dictionary<string, string> { ["api_key"] = Secret };
        (string Method, string Route, object? Body)[] calls =
        [
            ("GET", Connections(company), null),
            ("POST", Connections(company), new { provider = "simulated", environment = "simulated", contract = "own", settings = new { }, secrets = secretBody }),
            ("POST", Connections(company), new { provider = "simulated", environment = "simulated", contract = "default", settings = new { }, secrets = secretBody }),
            ("POST", Connections(company), new { provider = "simulated", environment = "x", contract = "own", secrets = secretBody }),
            ("PUT", $"{Connections(company)}/{id}", new { settings = new { }, secrets = secretBody, rowVersion = version }),
            ("PUT", $"{Connections(company)}/{id}", new { settings = new { }, rowVersion = version }),
            ("POST", $"{Connections(company)}/{id}/test", null),
            ("POST", $"{Connections(company)}/{id}/activate", null),
            ("POST", $"{Connections(company)}/{id}/close", null),
        ];
        foreach (var (method, route, body) in calls)
        {
            using var response = await AccessTestData.SendAsync(company.Client, method, route, body);
            var text = await response.Content.ReadAsStringAsync(Ct);
            text.ShouldNotContain(Secret);
            text.ShouldNotContain(stored);
        }

        (await company.SendAsync("GET", Connections(company), null)).GetProperty("connections")[0].GetProperty("hasSecrets").GetBoolean().ShouldBeTrue();
        api.Logs.Lines.ShouldNotBeEmpty();
        api.Logs.Lines.ShouldAllBe(line => !line.Contains(Secret, StringComparison.Ordinal) && !line.Contains(stored, StringComparison.Ordinal));
        JsonSerializer.Serialize(api.Api.Published.Events.Skip(before).Cast<object>()).ShouldNotContain(Secret);
    }

    // ---- Pasos -------------------------------------------------------------------------------------------------------

    private static string Connections(ConformanceCompany company) => Connections(company.Company);

    private static string Connections(Guid companyId) => $"/api/v1/localization/fiscal/companies/{companyId}/connections";

    private static object Connection(string scenario, string? minutes = null)
    {
        var settings = new Dictionary<string, string> { ["scenario"] = scenario };
        if (minutes is not null)
        {
            settings["outage_minutes"] = minutes;
        }

        return new { provider = "simulated", environment = "simulated", contract = "default", settings };
    }

    private static (string Method, string Route, object? Body, bool Writes)[] Endpoints(Guid company, Guid connection, Guid document) =>
    [
        ("GET", Connections(company), null, false),
        ("POST", Connections(company), Connection("accept"), true),
        ("PUT", $"{Connections(company)}/{connection}", new { settings = new { scenario = "accept" }, rowVersion = 1 }, true),
        ("POST", $"{Connections(company)}/{connection}/test", null, true),
        ("POST", $"{Connections(company)}/{connection}/activate", null, true),
        ("POST", $"{Connections(company)}/{connection}/close", null, true),
        ("GET", Documents, null, false),
        ("GET", $"{Documents}/providers", null, false),
        ("GET", $"{Documents}/{document}", null, false),
        ("GET", $"{Documents}/{document}/content", null, false),
        ("GET", $"{Documents}/{document}/receipt", null, false),
        ("GET", $"{Documents}/{document}/pdf", null, false),
        ("POST", $"{Documents}/{document}/resend", null, true),
        ("POST", $"{Documents}/{document}/deliver", null, true),
    ];

    private async Task<ConformanceCompany> CompanyAsync()
    {
        var company = await ConformanceCompany.CreateAsync(api, "co");
        await MarkAsTestAsync(api, company);
        return company;
    }

    /// <summary>Una conexión activa y una factura rechazada con ella.</summary>
    private async Task<(Guid Connection, Guid Submission)> SampleAsync(ConformanceCompany company)
    {
        var connection = await ConnectAsync(company, "reject");
        await IssueAsync(company);
        return (connection, (await ListAsync(company.Client)).Single().GetProperty("id").GetGuid());
    }

    private static Task<JsonElement> CreateAsync(ConformanceCompany company, string scenario, string? minutes = null) =>
        company.SendAsync("POST", Connections(company), Connection(scenario, minutes));

    /// <summary>Crea, prueba y activa, con el worker de por medio.</summary>
    private async Task<Guid> ConnectAsync(ConformanceCompany company, string scenario)
    {
        var id = (await CreateAsync(company, scenario)).GetProperty("id").GetGuid();
        await company.SendAsync("POST", $"{Connections(company)}/{id}/test", new { });
        await TestConnectionAsync(api, company, id);
        Text(await company.SendAsync("POST", $"{Connections(company)}/{id}/activate", new { }), "status").ShouldBe("active");
        return id;
    }

    private static async Task ConfigureAsync(ConformanceCompany company, Guid id, string scenario)
    {
        var current = (await company.SendAsync("GET", Connections(company), null)).GetProperty("connections").EnumerateArray()
            .Single(c => c.GetProperty("id").GetGuid() == id);
        await company.SendAsync(
            "PUT", $"{Connections(company)}/{id}", new { settings = new { scenario }, rowVersion = current.GetProperty("rowVersion").GetUInt32() });
    }

    private static async Task<IssuedDocument> IssueAsync(ConformanceCompany company)
    {
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        return invoice;
    }

    private static string NumberOf(IssuedDocument document) => document.Body.GetProperty("header").GetProperty("number").GetString()!;

    private async Task<HttpClient> UserAsync(
        ConformanceCompany company, string[]? permissions = null, string? scopeKind = null, Guid? scopeId = null,
        (string[] Permissions, Guid Branch)? also = null)
    {
        var user = await IdentityTestData.CreateUserAsync(api.Database.AppServices, company.Stock.TenantId);
        if (permissions is not null)
        {
            await GrantAsync(permissions, scopeKind, scopeId);
        }

        if (also is { } more)
        {
            await GrantAsync(more.Permissions, "branch", more.Branch);
        }

        return api.Api.ClientFor(user);

        async Task GrantAsync(string[] names, string? kind, Guid? id)
        {
            var role = await AccessTestData.CreateRoleAsync(company.Client, "Rol " + Guid.NewGuid().ToString("N"), names);
            await AccessTestData.AssignAsync(company.Client, user.Id, role.Id, kind, id);
        }
    }

    private static async Task ShouldBeForbiddenAsync(HttpClient client, string method, string route, object? body)
    {
        using var response = await AccessTestData.SendAsync(client, method, route, body);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{method} {route}: {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private static async Task<List<JsonElement>> ListAsync(HttpClient client, string query = "")
    {
        using var response = await client.GetAsync($"{Documents}?{query}", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return [.. (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray()];
    }

    private static async Task<IEnumerable<string?>> ProvidersAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>($"{Documents}/providers", Ct)).EnumerateArray().Select(p => Text(p, "value"));

    private static string? Text(JsonElement element, string property) => element.GetProperty(property).GetString();
}
