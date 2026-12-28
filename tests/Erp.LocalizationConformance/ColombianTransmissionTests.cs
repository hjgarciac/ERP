using System.Text.Json;
using Erp.Documents.Issuing;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using static Erp.LocalizationConformance.FiscalWorkerSteps;

namespace Erp.LocalizationConformance;

/// <summary>
/// La transmisión completa con el proveedor simulado de Colombia: documentos emitidos por la Api y los mismos pasos que da el
/// worker. Cada caso usa su propio tenant, porque el escenario del simulador es de la conexión de la empresa.
/// </summary>
public sealed class ColombianTransmissionTests(ConformanceApi api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_electronic_document_is_validated_and_repeating_the_message_sends_nothing_more()
    {
        using var company = await CompanyAsync("accept");
        foreach (var type in new[] { "sales.invoice", "sales.pos_ticket", "sales.credit_note", "sales.debit_note", "purchasing.support_document" })
        {
            var before = api.Api.Published.Events.Count;
            var issued = await new DocumentFlows(company).IssueAsync(type);

            // En orden: una nota anuncia antes su factura.
            var announced = api.Api.Published.Events.Skip(before).OfType<FiscalDocumentIssued>().ToList();
            announced.ShouldContain(e => e.DocumentId == issued.Id);
            foreach (var (id, store) in announced)
            {
                await TransmitAsync(company, id, store);
                await TransmitAsync(company, id, store);
            }

            var sent = await RowAsync(company, issued.Id);
            (sent.Status, sent.Attempts, sent.DueTransition, sent.NextAttemptAt).ShouldBe(("accepted", 1, null, null), type);
            sent.TrackingId.ShouldStartWith("SIMULADO-");
            (await FiscalStatusAsync(company, issued)).ShouldBe("validated", type);
        }
    }

    [Fact]
    public async Task A_document_that_is_not_electronic_is_not_announced()
    {
        using var company = await CompanyAsync("accept");
        var order = await new DocumentFlows(company).IssueAsync("sales.order");

        api.Api.Published.Events.OfType<FiscalDocumentIssued>().ShouldNotContain(e => e.DocumentId == order.Id);
    }

    [Fact]
    public async Task A_rejected_document_shows_why_and_is_sent_again_with_the_same_number()
    {
        using var company = await CompanyAsync("reject");
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);

        (await FiscalStatusAsync(company, invoice)).ShouldBe("rejected");
        (await company.Stock.ScalarAsync<string>("SELECT status_reason FROM sales.document WHERE id = @Id", new { invoice.Id })).ShouldContain("SIM-01");

        await ConfigureAsync(company, "accept");
        (await ResendAsync(company, invoice.Id)).IsSuccess.ShouldBeTrue();
        await RunAsync(api, company);

        var second = await RowAsync(company, invoice.Id);
        (second.Status, second.Round, second.Number).ShouldBe(("accepted", 2, invoice.Body.GetProperty("header").GetProperty("number").GetString()));
        (await FiscalStatusAsync(company, invoice)).ShouldBe("validated");
        (await ResendAsync(company, invoice.Id)).Error.Code.ShouldBe("localization.fiscal.not_resendable");
    }

    [Theory]
    [InlineData("delay", "pending")]
    [InlineData("lost_response", "uncertain")]
    public async Task What_may_have_arrived_is_asked_about_not_sent_again_and_cannot_be_voided_meanwhile(string scenario, string status)
    {
        using var company = await CompanyAsync(scenario);
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);

        (await RowAsync(company, invoice.Id)).Status.ShouldBe(status);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("issued");
        (await company.RefusedAsync("POST", $"/api/v1/sales/invoices/{invoice.Id}/void", new { reason = "Prueba" }))
            .ShouldBe("localization.fiscal.transmission_in_progress");

        await HurryAsync(company);
        await RunAsync(api, company);
        var settled = await RowAsync(company, invoice.Id);
        (settled.Status, settled.Attempts).ShouldBe(("accepted", 1), "Se consultó: enviarlo otra vez podría duplicarlo.");
        (await FiscalStatusAsync(company, invoice)).ShouldBe("validated");
    }

    [Fact]
    public async Task A_worker_that_died_while_sending_leaves_a_document_that_is_asked_about()
    {
        using var company = await CompanyAsync("outage");
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        await company.Stock.ScalarAsync<int>(
            "UPDATE localization.fiscal_submission SET status = 'sending', may_have_arrived = true WHERE document_id = @Id RETURNING 1", new { invoice.Id });

        await HurryAsync(company);
        await RunAsync(api, company);
        var doubtful = await RowAsync(company, invoice.Id);
        (doubtful.Status, doubtful.MayHaveArrived, doubtful.Attempts).ShouldBe(("uncertain", true, 1));

        await ConfigureAsync(company, "accept");
        await HurryAsync(company);
        await RunAsync(api, company);
        var settled = await RowAsync(company, invoice.Id);
        (settled.Status, settled.Attempts).ShouldBe(("accepted", 1));
    }

    [Fact]
    public async Task A_long_outage_puts_the_document_in_contingency_and_it_is_transmitted_when_the_provider_returns()
    {
        using var company = await CompanyAsync("outage");
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("issued");

        using var metrics = new RecordedMetrics();
        await RunAsync(api, company);
        (await RowAsync(company, invoice.Id)).Attempts.ShouldBe(1, "Aún no le toca.");
        var tenant = company.Stock.TenantId;
        var waiting = metrics.Observe(FiscalMetrics.DepthMetric, tenant).ShouldHaveSingleItem();
        (waiting.Tag("status"), waiting.Value).ShouldBe(("queued", 1d));
        metrics.Observe(FiscalMetrics.AgeMetric, tenant).ShouldHaveSingleItem().Value.ShouldBeGreaterThan(0);

        await HurryAsync(company, failingForMinutes: 120);
        await RunAsync(api, company);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("contingency");
        (await company.RefusedAsync("POST", $"/api/v1/sales/invoices/{invoice.Id}/void", new { reason = "Prueba" }))
            .ShouldBe("sales.invoice.credit_note_required");

        await HurryAsync(company);
        await RunAsync(api, company);
        (await RowAsync(company, invoice.Id)).Status.ShouldBe("queued", "Sigue caído y se sigue intentando.");

        await ConfigureAsync(company, "accept");
        await HurryAsync(company);
        await RunAsync(api, company);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("validated");
    }

    [Fact]
    public async Task Without_a_connection_the_document_stays_issued_until_someone_resends_it()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "co");
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);

        var blocked = await RowAsync(company, invoice.Id);
        (blocked.Status, blocked.ErrorCode, blocked.NextAttemptAt).ShouldBe(("blocked", "localization.fiscal.connection_required", null));
        (await FiscalStatusAsync(company, invoice)).ShouldBe("issued");

        await MarkAsTestAsync(api, company);
        await ActivateAsync(company, "accept");
        await RunAsync(api, company);
        (await RowAsync(company, invoice.Id)).Status.ShouldBe("blocked", "Activar una conexión no transmite solo lo viejo.");

        (await ResendAsync(company, invoice.Id)).IsSuccess.ShouldBeTrue();
        await RunAsync(api, company);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("validated");
    }

    [Fact]
    public async Task A_document_voided_before_being_sent_is_never_sent()
    {
        using var company = await CompanyAsync("outage");
        var waiting = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, waiting.Id);
        await waiting.Correct();
        (await RowAsync(company, waiting.Id)).Status.ShouldBe("cancelled");
        (await ResendAsync(company, waiting.Id)).Error.Code.ShouldBe("localization.fiscal.not_resendable");

        // Anulado antes de que el worker recibiera el aviso.
        var early = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await early.Correct();
        await TransmitAsync(company, early.Id);
        (await CountAsync(company, early.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task A_note_waits_for_the_invoice_it_corrects()
    {
        using var company = await CompanyAsync("delay");
        var flows = new DocumentFlows(company);
        var invoice = await flows.IssueAsync("sales.invoice");
        var note = await flows.CreditAsync(invoice);
        await TransmitAsync(company, invoice.Id);
        await TransmitAsync(company, note.Id);
        var waiting = await RowAsync(company, note.Id);
        (waiting.Status, waiting.ErrorCode, waiting.Attempts).ShouldBe(("queued", "localization.fiscal.reference_pending", 0));

        for (var pass = 0; pass < 3; pass++)
        {
            await HurryAsync(company);
            await RunAsync(api, company);
        }

        (await RowAsync(company, note.Id)).Status.ShouldBe("accepted");
        var payload = await company.Stock.ScalarAsync<byte[]>(
            "SELECT payload FROM localization.fiscal_submission WHERE document_id = @Id", new { note.Id });
        JsonDocument.Parse(payload).RootElement.GetProperty("references")[0].GetProperty("Number").GetString()
            .ShouldBe(invoice.Body.GetProperty("header").GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_note_of_a_document_accepted_in_another_environment_is_never_sent()
    {
        using var company = await CompanyAsync("accept");
        var flows = new DocumentFlows(company);
        var invoice = await flows.IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        var used = (await RowAsync(company, invoice.Id)).ConnectionId;
        await ActivateAsync(company, "accept");

        // Solo hay proveedor simulado: el ambiente distinto es el de la factura. La regla es la misma en los dos sentidos.
        await company.Stock.ScalarAsync<int>("UPDATE localization.fiscal_connection SET environment = 'production' WHERE id = @used RETURNING 1", new { used });
        var note = await flows.CreditAsync(invoice);
        await TransmitAsync(company, note.Id);

        var refused = await RowAsync(company, note.Id);
        (refused.Status, refused.ErrorCode, refused.Attempts, refused.NextAttemptAt)
            .ShouldBe(("failed", "localization.fiscal.reference_other_environment", 0, null));
        (await FiscalStatusAsync(company, note)).ShouldBe("issued");
    }

    [Fact]
    public async Task What_the_simulator_validated_is_not_sent_again_nor_changes_when_the_company_changes_connection()
    {
        using var company = await CompanyAsync("accept");
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        var before = await RowAsync(company, invoice.Id);

        await ActivateAsync(company, "reject");
        (await ResendAsync(company, invoice.Id)).Error.Code.ShouldBe("localization.fiscal.not_resendable");
        await TransmitAsync(company, invoice.Id);
        await HurryAsync(company);
        await RunAsync(api, company);

        var after = await RowAsync(company, invoice.Id);
        (after.Id, after.Status, after.Attempts, after.ConnectionId, after.UniqueCode)
            .ShouldBe((before.Id, "accepted", 1, before.ConnectionId, before.UniqueCode));
        (await FiscalStatusAsync(company, invoice)).ShouldBe("validated");
    }

    [Fact]
    public async Task Changing_the_connection_keeps_the_old_one_for_what_was_already_sent_with_it()
    {
        using var company = await CompanyAsync("delay");
        var before = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, before.Id);
        var first = (await RowAsync(company, before.Id)).ConnectionId;

        var second = await ActivateAsync(company, "reject");
        var after = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, after.Id);
        await HurryAsync(company);
        await RunAsync(api, company);

        var (old, recent) = (await RowAsync(company, before.Id), await RowAsync(company, after.Id));
        (old.Status, old.ConnectionId).ShouldBe(("accepted", first));
        (recent.Status, recent.ConnectionId).ShouldBe(("rejected", second));
        (await company.Stock.ScalarAsync<long>("SELECT count(*) FROM localization.fiscal_connection WHERE status = 'active'")).ShouldBe(1);
    }

    [Fact]
    public async Task Two_companies_of_the_same_tenant_use_their_own_connections()
    {
        using var company = await CompanyAsync("accept", plan: "corporate");
        var other = await company.SendAsync("POST", "/api/v1/organization/companies", new
        {
            legalName = "Otra empresa", countryCode = "CO", baseCurrency = "COP", taxIdType = "co_nit", taxId = "900100201",
            localizationPackage = "co", localizationVersion = company.Package.Manifest.Version.ToString(), ext = company.Profile.Company.Ext, isActive = true,
        });
        var otherId = other.GetProperty("id").GetGuid();
        await ActivateAsync(company, "reject", otherId);

        var connections = await company.InScopeAsync(async (services, ct) =>
        {
            var store = services.GetRequiredService<IFiscalStore>();
            return (Mine: await store.FindActiveConnectionAsync(company.Company, ct), Other: await store.FindActiveConnectionAsync(otherId, ct));
        });
        connections.Mine!.Settings.ShouldContain("accept");
        connections.Other!.Settings.ShouldContain("reject");
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        var theirs = await IssueForAsync(company, otherId);
        await TransmitAsync(company, invoice.Id);
        await TransmitAsync(company, theirs);

        var (mine, second) = (await RowAsync(company, invoice.Id), await RowAsync(company, theirs));
        (mine.Status, mine.ConnectionId).ShouldBe(("accepted", connections.Mine.Id));
        (second.Status, second.ConnectionId, second.CompanyId).ShouldBe(("rejected", connections.Other.Id, otherId));
    }

    [Fact]
    public async Task The_simulator_is_refused_outside_a_test_tenant_also_in_the_worker()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "co");
        (await CreateAsync(company, "accept")).Error.Code.ShouldBe("localization.fiscal.simulator_not_allowed");

        // Aunque la conexión estuviera activa (datos copiados de otro ambiente), el worker no la usa.
        await MarkAsTestAsync(api, company);
        await ActivateAsync(company, "accept");
        await MarkAsTestAsync(api, company, isTest: false);
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);

        var failed = await RowAsync(company, invoice.Id);
        (failed.Status, failed.ErrorCode, failed.Attempts).ShouldBe(("failed", "localization.fiscal.simulator_not_allowed", 0));
        (await FiscalStatusAsync(company, invoice)).ShouldBe("issued");
    }

    [Fact]
    public async Task A_connection_is_activated_only_after_testing_its_current_data()
    {
        using var company = await CompanyAsync("accept");
        var id = (await CreateAsync(company, "outage", minutes: "9999")).Value.Id;
        (await ActivateAsync(company, id)).Error.Code.ShouldBe("localization.fiscal.connection_not_tested");

        await TestAsync(company, id);
        (await ActivateAsync(company, id)).Error.Code.ShouldBe("localization.fiscal.connection_not_tested", "La prueba salió mal.");
        (await company.Stock.ScalarAsync<string>("SELECT test_error_code FROM localization.fiscal_connection WHERE id = @id", new { id }))
            .ShouldBe("localization.co.simulator_scenario_invalid");

        await ConnectionsAsync(company, (c, ct) => c.ConfigureAsync(id, Settings("accept"), new Dictionary<string, string>(), ct));
        await TestAsync(company, id);
        await ConnectionsAsync(company, (c, ct) => c.ConfigureAsync(id, Settings("reject"), new Dictionary<string, string>(), ct));
        (await ActivateAsync(company, id)).Error.Code.ShouldBe("localization.fiscal.connection_not_tested", "Lo probado era otra cosa.");

        await TestAsync(company, id);
        (await ActivateAsync(company, id)).IsSuccess.ShouldBeTrue();
        await ConnectionsAsync(company, (c, ct) => c.CloseAsync(id, ct));
        (await ActivateAsync(company, id)).Error.Code.ShouldBe("localization.fiscal.connection_closed");
    }

    [Fact]
    public async Task Unknown_providers_fields_and_misplaced_credentials_are_refused()
    {
        using var company = await CompanyAsync("accept");
        var none = new Dictionary<string, string>();
        var key = new Dictionary<string, string> { ["api_key"] = "valor-secreto" };

        await ShouldFail(new("other", FiscalEnvironment.Simulated, FiscalContracts.Default, none, none), "localization.fiscal.provider_unknown");
        await ShouldFail(new("simulated", FiscalEnvironment.Production, FiscalContracts.Default, none, none), "localization.fiscal.provider_unknown");
        await ShouldFail(new("simulated", FiscalEnvironment.Simulated, "x", none, none), "localization.fiscal.contract_unknown");
        await ShouldFail(new("simulated", FiscalEnvironment.Simulated, FiscalContracts.Default, none, key), "localization.fiscal.secrets_not_allowed");
        await ShouldFail(new("simulated", FiscalEnvironment.Simulated, FiscalContracts.Own, key, none), "localization.fiscal.field_invalid");
        await ShouldFail(new("simulated", FiscalEnvironment.Simulated, FiscalContracts.Own, Settings("x"), none), "localization.fiscal.field_invalid");

        async Task ShouldFail(NewFiscalConnection data, string code)
        {
            var created = await ConnectionsAsync(company, (c, ct) => c.CreateAsync(company.Company, data, ct));
            created.Error.Code.ShouldBe(code);
            created.Error.ToString().ShouldNotContain("valor-secreto");
        }
    }

    [Fact]
    public async Task Another_tenant_sees_neither_the_connections_nor_the_transmissions()
    {
        using var company = await CompanyAsync("accept");
        using var intruder = await ConformanceCompany.CreateAsync(api, "co");
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        var sent = await RowAsync(company, invoice.Id);

        (await intruder.Stock.ScalarAsync<long>("SELECT count(*) FROM localization.fiscal_connection")).ShouldBe(0);
        (await intruder.Stock.ScalarAsync<long>("SELECT count(*) FROM localization.fiscal_submission")).ShouldBe(0);
        (await ActivateAsync(intruder, sent.ConnectionId!.Value)).Error.Code.ShouldBe("localization.fiscal.connection_not_found");
        (await ResendAsync(intruder, invoice.Id)).Error.Code.ShouldBe("localization.fiscal.document_not_found");
        await TransmitAsync(intruder, invoice.Id);
        (await CountAsync(company, invoice.Id)).ShouldBe(1);
    }

    [Fact]
    public async Task Several_workers_at_once_send_a_document_only_once()
    {
        using var company = await CompanyAsync("accept");
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => TransmitAsync(company, invoice.Id)));

        (await CountAsync(company, invoice.Id)).ShouldBe(1);
        var sent = await RowAsync(company, invoice.Id);
        (sent.Status, sent.Attempts).ShouldBe(("accepted", 1));
        (await FiscalStatusAsync(company, invoice)).ShouldBe("validated");
    }

    [Fact]
    public async Task Credentials_are_stored_encrypted_and_never_reach_the_audit_log()
    {
        using var company = await CompanyAsync("accept");
        var id = await company.InScopeAsync(async (services, ct) =>
        {
            var (store, protector) = (services.GetRequiredService<IFiscalStore>(), services.GetRequiredService<IFiscalSecretProtector>());
            var secrets = protector.Protect(new Dictionary<string, string> { ["api_key"] = "valor-secreto" });
            protector.Unprotect(secrets)!["api_key"].ShouldBe("valor-secreto");
            protector.Unprotect("no es un valor cifrado").ShouldBeNull();
            var connection = CompanyFiscalConnection.Create(company.Company, "co", "x", FiscalEnvironment.Test, FiscalContracts.Own, "{}", secrets);
            store.Add(connection);
            await store.SaveAsync(ct);
            return connection.Id;
        });

        var stored = await company.Stock.ScalarAsync<string>("SELECT protected_secrets FROM localization.fiscal_connection WHERE id = @id", new { id });
        stored.ShouldNotContain("valor-secreto");
        var audited = await company.Stock.ScalarAsync<string>(
            "SELECT string_agg(l::text, ' ') FROM audit.audit_log l WHERE l::text LIKE '%' || @id || '%'", new { id = id.ToString() });
        audited.ShouldNotBeNullOrEmpty();
        audited.ShouldNotContain("valor-secreto");
        audited.ShouldNotContain(stored);
    }

    // ---- Pasos -------------------------------------------------------------------------------------------------------

    /// <summary>Empresa de un tenant de prueba, con el simulador activo en ese escenario.</summary>
    private async Task<ConformanceCompany> CompanyAsync(string scenario, string plan = "sme")
    {
        var company = await ConformanceCompany.CreateAsync(api, "co", plan: plan);
        await MarkAsTestAsync(api, company);
        await ActivateAsync(company, scenario);
        return company;
    }

    /// <summary>Una factura de otra empresa del tenant, con su sucursal, su almacén y su numeración.</summary>
    private async Task<Guid> IssueForAsync(ConformanceCompany company, Guid owner)
    {
        await company.InScopeAsync((services, ct) => services.GetRequiredService<IPackageSeeder>().SeedAsync(ct));
        var branch = Branch.Create(owner, "C", "Sucursal C", null, OrganizationTestData.Bogota, true).Value;
        var warehouse = Warehouse.Create(branch.Id, "C1", "Almacén C", WarehouseType.Normal, false, true).Value;
        await OrganizationTestData.SaveAsync(api.Database.AppServices, company.Stock.TenantId, branch, warehouse);
        await company.Stock.NumberAsync("sales.invoice", "C", owner, branch.Id);
        await company.Stock.ScalarAsync<int>(
            "UPDATE organization.branch SET municipality_code = @Municipality WHERE id = @Id RETURNING 1",
            new { company.Profile.Company.Municipality, branch.Id });
        await company.Stock.StockAsync(InventoryScenario.Line(company.Product, new StockPlace(warehouse.Id), 10));
        var issued = await company.SendAsync("POST", "/api/v1/sales/invoices", new
        {
            branchId = branch.Id, partyId = company.Party, warehouseId = warehouse.Id, payment = new { kind = "credit", creditDays = 30 },
            lines = new[] { new { productId = company.Product.Id, quantity = "3" } }, issue = true,
        });
        return issued.GetProperty("header").GetProperty("id").GetGuid();
    }

    private static Dictionary<string, string> Settings(string scenario, string? minutes = null)
    {
        var settings = new Dictionary<string, string> { ["scenario"] = scenario };
        if (minutes is not null)
        {
            settings["outage_minutes"] = minutes;
        }

        return settings;
    }

    private static Task<T> ConnectionsAsync<T>(ConformanceCompany company, Func<FiscalConnections, CancellationToken, Task<T>> work) =>
        company.InScopeAsync((services, ct) => work(services.GetRequiredService<FiscalConnections>(), ct));

    private static Task<Result<CompanyFiscalConnection>> CreateAsync(
        ConformanceCompany company, string scenario, Guid? owner = null, string? minutes = null) =>
        ConnectionsAsync(company, (c, ct) => c.CreateAsync(
            owner ?? company.Company,
            new NewFiscalConnection(
                "simulated", FiscalEnvironment.Simulated, FiscalContracts.Default, Settings(scenario, minutes), new Dictionary<string, string>()),
            ct));

    private static Task<Result> ActivateAsync(ConformanceCompany company, Guid id) => ConnectionsAsync(company, (c, ct) => c.ActivateAsync(id, ct));

    private async Task<Guid> ActivateAsync(ConformanceCompany company, string scenario, Guid? owner = null)
    {
        var id = (await CreateAsync(company, scenario, owner)).Value.Id;
        await TestAsync(company, id);
        (await ActivateAsync(company, id)).IsSuccess.ShouldBeTrue();
        return id;
    }

    /// <summary>La pide una persona y la hace el worker.</summary>
    private async Task TestAsync(ConformanceCompany company, Guid id)
    {
        (await ConnectionsAsync(company, (c, ct) => c.RequestTestAsync(id, ct))).IsSuccess.ShouldBeTrue();
        await TestConnectionAsync(api, company, id);
    }

    private static async Task ConfigureAsync(ConformanceCompany company, string scenario)
    {
        var active = await company.Stock.ScalarAsync<Guid>("SELECT id FROM localization.fiscal_connection WHERE status = 'active'");
        (await ConnectionsAsync(company, (c, ct) => c.ConfigureAsync(active, Settings(scenario), new Dictionary<string, string>(), ct))).IsSuccess.ShouldBeTrue();
    }

    private static Task<Result> ResendAsync(ConformanceCompany company, Guid documentId) =>
        company.InScopeAsync((services, ct) => services.GetRequiredService<FiscalSubmissions>().ResendAsync("sales", documentId, ct));

    private static Task<string> FiscalStatusAsync(ConformanceCompany company, IssuedDocument document) => company.Stock.ScalarAsync<string>(
        $"SELECT fiscal_status FROM {document.Type.Split('.')[0]}.document WHERE id = @Id", new { document.Id });

    private static Task<long> CountAsync(ConformanceCompany company, Guid documentId) =>
        company.Stock.ScalarAsync<long>("SELECT count(*) FROM localization.fiscal_submission WHERE document_id = @documentId", new { documentId });

    private static async Task<FiscalSubmission> RowAsync(ConformanceCompany company, Guid documentId) =>
        (await company.InScopeAsync((services, ct) => services.GetRequiredService<IFiscalStore>().FindLatestAsync(documentId, ct))).ShouldNotBeNull();
}
