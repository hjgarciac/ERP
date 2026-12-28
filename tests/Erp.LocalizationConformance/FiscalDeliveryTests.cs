using System.Net;
using System.Text;
using System.Text.Json;
using Erp.BuildingBlocks.Mail;
using Erp.Documents.Issuing;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Localization;
using Erp.Modules.Localization.Contracts;
using Erp.SharedKernel.Results;
using static Erp.LocalizationConformance.FiscalWorkerSteps;

namespace Erp.LocalizationConformance;

/// <summary>
/// Lo que sigue a la aceptación: el PDF con su código, el archivo guardado y el correo al tercero, con los mismos pasos que da el
/// worker. Lo que nunca puede pasar: que un cliente reciba algo simulado o de prueba, o dos veces lo mismo sin que nadie lo pida.
/// </summary>
public sealed class FiscalDeliveryTests(ConformanceApi api) : IDisposable
{
    private const string Documents = "/api/v1/localization/fiscal/documents";
    private const string Customer = "facturas@cliente.example";
    private const string Mark = "SIMULADO, SIN VALIDEZ FISCAL";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => (api.Delivery.Answer, api.Delivery.ConverterDown) = (Result.Success(), false);

    [Fact]
    public async Task An_accepted_invoice_is_sent_once_to_the_test_mailbox_with_its_pdf_and_xml_marked_as_simulated()
    {
        using var company = await CompanyAsync();
        await AddContactAsync(company, Customer);
        var invoice = await AcceptAsync(company);
        await DeliverAsync(api, company, invoice.Id);
        await DeliverAsync(api, company, invoice.Id);
        await HurryDeliveriesAsync(company);
        await RunDeliveriesAsync(api, company);

        var detail = await DetailAsync(company, invoice.Id);
        var sent = detail.GetProperty("deliveries").EnumerateArray().ShouldHaveSingleItem();
        (Text(sent, "status"), Text(sent, "recipient"), Text(sent, "errorCode")).ShouldBe(("sent", FakeDelivery.TestMailbox, null));
        var mail = MailsOf(sent).ShouldHaveSingleItem();
        mail.To.ShouldBe(FakeDelivery.TestMailbox);
        mail.Subject.ShouldStartWith($"[{Mark}] Factura ");
        mail.Body.ShouldContain(Mark);
        mail.Body.ShouldContain(Customer, Case.Sensitive, "Dice a quién le habría llegado.");
        mail.Body.ShouldContain("Tercero co");
        mail.Body.ShouldNotContain("{");
        (await FiscalStatusAsync(company, invoice)).ShouldBe("delivered");

        var number = invoice.Body.GetProperty("header").GetProperty("number").GetString();
        mail.Attachments.Select(a => a.FileName).ShouldBe([$"SIMULADO-{number}.pdf", $"SIMULADO-{number}.xml"]);
        var pdf = Encoding.UTF8.GetString(mail.Attachments[0].Content.Span);
        var code = Text(detail.GetProperty("rounds")[0], "uniqueCode")!;
        code.ShouldStartWith("SIMULADO-");
        foreach (var expected in new[] { Mark, code, "data:image/png;base64,", "Empresa co", "Tercero co", "Factura", "900" })
        {
            pdf.ShouldContain(expected);
        }

        Encoding.UTF8.GetString(mail.Attachments[1].Content.Span).ShouldContain(code);
        api.Logs.Lines.ShouldAllBe(line => !line.Contains(Customer));
    }

    [Fact]
    public async Task Each_step_reads_the_lines_only_to_send_them_or_print_them()
    {
        using var company = await CompanyAsync();
        await AddContactAsync(company, Customer);
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");

        // Ponerlo en la fila y cambiar su estado solo miran la cabecera.
        (await LineReadsAsync(() => TransmitAsync(company, invoice.Id))).ShouldBe(1);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("validated");
        (await LineReadsAsync(() => DeliverAsync(api, company, invoice.Id))).ShouldBe(1);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("delivered");

        static async Task<int> LineReadsAsync(Func<Task> work) =>
            (await RecordedQueries.RecordAsync(work)).Count(sql => sql.Contains("sales.document_line AS", StringComparison.Ordinal) && !sql.Contains("document_line_tax", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_files_are_downloaded_as_stored_and_only_by_who_can_see_the_document()
    {
        using var company = await CompanyAsync();
        using var intruder = await CompanyAsync();
        await AddContactAsync(company, Customer);
        var invoice = await AcceptAsync(company);
        await DeliverAsync(api, company, invoice.Id);
        var detail = await DetailAsync(company, invoice.Id);
        (detail.GetProperty("hasPdf").GetBoolean(), detail.GetProperty("canDeliver").GetBoolean()).ShouldBe((true, true));
        detail.GetProperty("rounds")[0].GetProperty("hasReceipt").GetBoolean().ShouldBeTrue();
        var route = $"{Documents}/{Text(detail.GetProperty("document"), "id")}";
        using var elsewhere = await UserAsync(company, company.Stock.Structure.BranchB, FiscalPermissions.DocumentRead, FiscalPermissions.DocumentDeliver);

        var attached = MailsOf(detail.GetProperty("deliveries")[0]).Single().Attachments;
        foreach (var (file, type, content) in new[] { ("pdf", "application/pdf", attached[0]), ("receipt", "application/xml", attached[1]) })
        {
            using var response = await AccessTestData.SendAsync(company.Client, "GET", $"{route}/{file}");
            (response.StatusCode, response.Content.Headers.ContentType!.MediaType).ShouldBe((HttpStatusCode.OK, type));
            response.Content.Headers.ContentDisposition!.FileNameStar!.ShouldBe(content.FileName);
            (await response.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(content.Content.ToArray());
            foreach (var client in new[] { intruder.Client, elsewhere })
            {
                await AccessTestData.ShouldFailAsync(
                    await AccessTestData.SendAsync(client, "GET", $"{route}/{file}"), HttpStatusCode.NotFound, "localization.fiscal.document_not_found");
            }
        }

        foreach (var client in new[] { intruder.Client, elsewhere })
        {
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(client, "POST", $"{route}/deliver"), HttpStatusCode.NotFound, "localization.fiscal.document_not_found");
        }

        (await intruder.Stock.ScalarAsync<long>("SELECT count(*) FROM localization.fiscal_delivery")).ShouldBe(0);
        (await DetailAsync(company, invoice.Id)).GetProperty("deliveries").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Without_an_email_the_document_stays_validated_and_is_sent_when_someone_adds_it()
    {
        using var company = await CompanyAsync();
        var invoice = await AcceptAsync(company);
        await DeliverAsync(api, company, invoice.Id);
        var missing = await DetailAsync(company, invoice.Id);
        Status(missing).ShouldBe(("no_recipient", "localization.fiscal.recipient_missing"));
        missing.GetProperty("hasPdf").GetBoolean().ShouldBeTrue("El PDF con el código no depende del correo.");
        (await FiscalStatusAsync(company, invoice)).ShouldBe("validated");

        await AddContactAsync(company, "viejo@cliente.example", isActive: false);
        await AddContactAsync(company, "otro@cliente.example");
        await AddContactAsync(company, Customer, isPrimary: true);
        await RequestAsync(company, missing);
        await DeliverAsync(api, company, invoice.Id);

        var detail = await DetailAsync(company, invoice.Id);
        Status(detail).ShouldBe(("sent", null));
        detail.GetProperty("deliveries").GetArrayLength().ShouldBe(2, "Cada envío queda como constancia.");
        MailsOf(detail.GetProperty("deliveries")[0]).Single().Body.ShouldContain(Customer);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("delivered");

        // Enviarlo otra vez, ya entregado, no cambia el documento.
        await RequestAsync(company, detail);
        await DeliverAsync(api, company, invoice.Id);
        var again = await DetailAsync(company, invoice.Id);
        Status(again).ShouldBe(("sent", null));
        (await company.Stock.ScalarAsync<long>("SELECT count(*) FROM localization.fiscal_delivery WHERE next_attempt_at IS NOT NULL")).ShouldBe(0);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("delivered");
    }

    [Fact]
    public async Task A_mail_server_or_a_converter_that_is_down_is_retried_and_a_bad_address_is_not()
    {
        using var company = await CompanyAsync();
        await AddContactAsync(company, Customer);
        var invoice = await AcceptAsync(company);
        api.Delivery.ConverterDown = true;
        await DeliverAsync(api, company, invoice.Id);
        Status(await DetailAsync(company, invoice.Id)).ShouldBe(("queued", "localization.fiscal.pdf_not_ready"));

        (api.Delivery.ConverterDown, api.Delivery.Answer) = (false, Result.Failure(MailErrors.Unavailable));
        await RunDeliveriesAsync(api, company);
        Status(await DetailAsync(company, invoice.Id)).ShouldBe(("queued", "localization.fiscal.pdf_not_ready"), "Aún no le toca.");
        await HurryDeliveriesAsync(company);
        await RunDeliveriesAsync(api, company);
        var waiting = await DetailAsync(company, invoice.Id);
        Status(waiting).ShouldBe(("queued", "mail.unavailable"));
        waiting.GetProperty("deliveries")[0].GetProperty("nextAttemptAt").ValueKind.ShouldBe(JsonValueKind.String);

        // Pedirlo mientras espera adelanta el mismo envío, no crea otro.
        api.Delivery.Answer = Result.Failure(MailErrors.RecipientRejected);
        await RequestAsync(company, waiting);
        await RunDeliveriesAsync(api, company);
        var refused = await DetailAsync(company, invoice.Id);
        Status(refused).ShouldBe(("failed", "mail.recipient_rejected"));
        refused.GetProperty("deliveries").GetArrayLength().ShouldBe(1);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("validated");
    }

    [Fact]
    public async Task Only_a_production_connection_of_a_real_tenant_writes_to_the_customer()
    {
        using var company = await CompanyAsync();
        await AddContactAsync(company, Customer);
        var invoice = await AcceptAsync(company);

        foreach (var (environment, isTest, to) in new[]
        {
            ("simulated", false, FakeDelivery.TestMailbox), ("test", false, FakeDelivery.TestMailbox), ("production", true, FakeDelivery.TestMailbox),
            ("production", false, Customer),
        })
        {
            await company.Stock.ScalarAsync<int>("UPDATE localization.fiscal_connection SET environment = @environment RETURNING 1", new { environment });
            await MarkAsTestAsync(api, company, isTest);
            var before = await DetailAsync(company, invoice.Id);
            if (Status(before).Status == "sent")
            {
                await RequestAsync(company, before);
            }

            await DeliverAsync(api, company, invoice.Id);
            var mail = MailsOf((await DetailAsync(company, invoice.Id)).GetProperty("deliveries")[0]).ShouldHaveSingleItem();
            mail.To.ShouldBe(to, environment);
            mail.Subject.Contains(Mark, StringComparison.Ordinal).ShouldBe(environment == "simulated");
            mail.Body.Contains("Correo de prueba", StringComparison.Ordinal).ShouldBe(to != Customer);
        }
    }

    [Fact]
    public async Task A_support_document_gets_its_pdf_but_is_not_sent_to_the_supplier()
    {
        using var company = await CompanyAsync();
        await AddContactAsync(company, Customer);
        var document = await AcceptAsync(company, "purchasing.support_document");
        await DeliverAsync(api, company, document.Id);

        var detail = await DetailAsync(company, document.Id);
        detail.GetProperty("deliveries").GetArrayLength().ShouldBe(0);
        (detail.GetProperty("hasPdf").GetBoolean(), detail.GetProperty("canDeliver").GetBoolean()).ShouldBe((true, false));
        (await company.RefusedAsync("POST", $"{Documents}/{Text(detail.GetProperty("document"), "id")}/deliver", new { })).ShouldBe("localization.fiscal.not_deliverable");
        (await FiscalStatusAsync(company, document)).ShouldBe("validated");
    }

    [Fact]
    public async Task A_rejected_document_is_not_delivered()
    {
        using var company = await CompanyAsync("reject");
        await AddContactAsync(company, Customer);
        var invoice = await AcceptAsync(company);

        (await company.Stock.ScalarAsync<long>("SELECT count(*) FROM localization.fiscal_delivery")).ShouldBe(0);
        var detail = await DetailAsync(company, invoice.Id);
        detail.GetProperty("canDeliver").GetBoolean().ShouldBeFalse();
        (await company.RefusedAsync("POST", $"{Documents}/{Text(detail.GetProperty("document"), "id")}/deliver", new { })).ShouldBe("localization.fiscal.not_deliverable");
    }

    [Fact]
    public async Task Several_workers_at_once_send_only_one_email()
    {
        using var company = await CompanyAsync();
        await AddContactAsync(company, Customer);
        var invoice = await AcceptAsync(company);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => DeliverAsync(api, company, invoice.Id)));

        MailsOf((await DetailAsync(company, invoice.Id)).GetProperty("deliveries")[0]).ShouldHaveSingleItem();
        (await FiscalStatusAsync(company, invoice)).ShouldBe("delivered");
    }

    // ---- Pasos -------------------------------------------------------------------------------------------------------

    /// <summary>Empresa de un tenant de prueba, con el simulador activo en ese escenario.</summary>
    private async Task<ConformanceCompany> CompanyAsync(string scenario = "accept")
    {
        var company = await ConformanceCompany.CreateAsync(api, "co");
        await MarkAsTestAsync(api, company);
        var connections = $"/api/v1/localization/fiscal/companies/{company.Company}/connections";
        var id = (await company.SendAsync(
            "POST", connections, new { provider = "simulated", environment = "simulated", contract = "default", settings = new { scenario } })).GetProperty("id").GetGuid();
        await company.SendAsync("POST", $"{connections}/{id}/test", new { });
        await TestConnectionAsync(api, company, id);
        await company.SendAsync("POST", $"{connections}/{id}/activate", new { });
        return company;
    }

    private static Task<JsonElement> AddContactAsync(ConformanceCompany company, string email, bool isPrimary = false, bool isActive = true) =>
        company.SendAsync("POST", $"/api/v1/parties/{company.Party}/contacts", new { name = "Contacto " + email, email, isPrimary, isActive });

    /// <summary>Emite un documento y lo transmite.</summary>
    private static async Task<IssuedDocument> AcceptAsync(ConformanceCompany company, string type = "sales.invoice")
    {
        var issued = await new DocumentFlows(company).IssueAsync(type);
        await TransmitAsync(company, issued.Id, type.Split('.')[0]);
        return issued;
    }

    private static Task<JsonElement> RequestAsync(ConformanceCompany company, JsonElement detail) =>
        company.SendAsync("POST", $"{Documents}/{Text(detail.GetProperty("document"), "id")}/deliver", new { });

    private static async Task<JsonElement> DetailAsync(ConformanceCompany company, Guid documentId)
    {
        var found = (await company.SendAsync("GET", $"{Documents}?documentId={documentId}", null)).GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        return await company.SendAsync("GET", $"{Documents}/{Text(found, "id")}", null);
    }

    private static (string? Status, string? Error) Status(JsonElement detail) =>
        detail.GetProperty("deliveries").EnumerateArray().Select(d => (Text(d, "status"), Text(d, "errorCode"))).FirstOrDefault();

    private IReadOnlyList<OutgoingMail> MailsOf(JsonElement delivery) => [.. api.Delivery.Sent.Where(m => m.Id == delivery.GetProperty("id").GetGuid())];

    private static Task<string> FiscalStatusAsync(ConformanceCompany company, IssuedDocument document) => company.Stock.ScalarAsync<string>(
        $"SELECT fiscal_status FROM {document.Type.Split('.')[0]}.document WHERE id = @Id", new { document.Id });

    private async Task<HttpClient> UserAsync(ConformanceCompany company, Guid branch, params string[] permissions)
    {
        var user = await IdentityTestData.CreateUserAsync(api.Database.AppServices, company.Stock.TenantId);
        var role = await AccessTestData.CreateRoleAsync(company.Client, "Rol " + Guid.NewGuid().ToString("N"), permissions);
        await AccessTestData.AssignAsync(company.Client, user.Id, role.Id, "branch", branch);
        return api.Api.ClientFor(user);
    }

    private static string? Text(JsonElement element, string name) =>
        element.GetProperty(name) is { ValueKind: not JsonValueKind.Null } value ? value.GetString() : null;
}
