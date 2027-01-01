using System.Net;
using System.Text;
using System.Text.Json;
using Erp.Documents.Issuing;
using Erp.Documents.Rendering;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Identity;
using Microsoft.Extensions.DependencyInjection;
using static Erp.LocalizationConformance.FiscalWorkerSteps;

namespace Erp.LocalizationConformance;

/// <summary>
/// Factura digital de Venezuela con la imprenta simulada (ADR-0042): documentos emitidos por la Api y los mismos pasos que da el worker, hasta el
/// PDF, el correo y el libro de ventas.
/// </summary>
public sealed class VenezuelanDigitalInvoiceTests(ConformanceApi api)
{
    private const string Documents = "/api/v1/localization/fiscal/documents";
    private const string Customer = "cliente@comprador.example";
    private const string NotYet = "Sin número de control: todavía no es una factura válida.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_printer_assigns_the_control_number_and_it_reaches_the_pdf_the_mail_and_the_sales_book()
    {
        using var company = await CompanyAsync("delay");
        await AddContactAndAddressAsync(company);
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");

        var before = await PrintAsync(company, invoice);
        before.ShouldContain(NotYet);
        before.ShouldNotContain("N.º de control:");

        // La recibe primero y asigna después, como una imprenta real.
        await TransmitAsync(company, invoice.Id);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("issued");
        (await HurryAsync(company)).ShouldBe(1);
        await RunAsync(api, company);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("assigned");

        var detail = await DetailAsync(company, invoice.Id);
        var control = detail.GetProperty("rounds")[0].GetProperty("controlNumber").GetString()!;
        control.ShouldMatch(@"^00-\d{8}$");

        var time = await company.Stock.ScalarAsync<string>(
            """
            SELECT to_char(d.issued_at AT TIME ZONE b.time_zone, 'HH24.MI.SS')
              FROM sales.document d JOIN organization.branch b ON b.tenant_id = d.tenant_id AND b.id = d.branch_id
             WHERE d.id = @Id
            """,
            new { invoice.Id });
        var sku = await company.Stock.ScalarAsync<string>("SELECT sku FROM catalog.products WHERE id = @Id", new { company.Product.Id });
        var html = await PrintAsync(company, invoice);
        html.ShouldSatisfyAllConditions(
            () => html.ShouldContain($"N.º de control:</span> <strong>{control}</strong>"),
            () => html.ShouldContain($"Hora de emisión:</span> {time}<"),
            () => html.ShouldContain($"{company.Stock.Today:dd'/'MM'/'yyyy}<"),
            () => html.ShouldContain("Domicilio fiscal:</span> Av. de Prueba, Edificio Ejemplo, Caracas"),
            () => html.ShouldContain("Dirección:</span> Calle del Cliente 1"),
            () => html.ShouldContain($"<td>{sku}</td>"),
            () => html.ShouldContain("Base imponible IVA 16 %"),
            () => html.ShouldContain("Imprenta digital simulada"),
            () => html.ShouldContain("N.º de control desde el 00-00000001 hasta el 00-99999999"),
            () => html.ShouldContain("SIMULADO, SIN VALIDEZ FISCAL"),
            () => html.ShouldNotContain(NotYet),
            () => html.ShouldNotContain("(E)"),
            () => html.ShouldNotContain("localization."));

        await DeliverAsync(api, company, invoice.Id);
        (await FiscalStatusAsync(company, invoice)).ShouldBe("delivered");
        var sent = (await DetailAsync(company, invoice.Id)).GetProperty("deliveries")[0].GetProperty("id").GetGuid();
        var mail = api.Delivery.Sent.Where(m => m.Id == sent).ShouldHaveSingleItem();
        mail.Body.ShouldContain("Número de control: " + control);
        Encoding.UTF8.GetString(mail.Attachments[0].Content.Span).ShouldContain(control);

        var number = invoice.Body.GetProperty("header").GetProperty("number").GetString()!;
        (await SalesBookAsync(company)).Split("\r\n").ShouldContain(l => l.Contains(number, StringComparison.Ordinal) && l.Contains(control, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("sales.credit_note")]
    [InlineData("sales.debit_note")]
    public async Task A_note_waits_for_its_invoice_and_says_its_control_number_and_amount(string type)
    {
        using var company = await CompanyAsync("accept");
        var before = api.Api.Published.Events.Count;
        var note = await new DocumentFlows(company).IssueAsync(type);
        await TransmitAsync(company, note.Id);
        (await FiscalStatusAsync(company, note)).ShouldBe("issued", "La imprenta todavía no conoce la factura.");

        foreach (var (id, store) in api.Api.Published.Events.Skip(before).OfType<FiscalDocumentIssued>().Where(e => e.DocumentId != note.Id))
        {
            await TransmitAsync(company, id, store);
        }

        await HurryAsync(company);
        await RunAsync(api, company);
        (await FiscalStatusAsync(company, note)).ShouldBe("assigned");

        var corrected = await company.Stock.ScalarAsync<Guid>("SELECT invoice_id FROM sales.correction_reference WHERE document_id = @Id", new { note.Id });
        var invoice = await DetailAsync(company, corrected);
        var control = invoice.GetProperty("rounds")[0].GetProperty("controlNumber").GetString()!;
        var html = await PrintAsync(company, note);
        html.ShouldContain($"N.º de control:</span> {control}");
        // 3 × 19,99 y su IVA.
        html.ShouldContain("Monto del documento corregido:</span> 69,57 VES");

        var payload = await company.Stock.ScalarAsync<string>(
            "SELECT convert_from(payload, 'UTF8') FROM localization.fiscal_submission WHERE document_id = @Id AND payload IS NOT NULL", new { note.Id });
        var reference = JsonDocument.Parse(payload).RootElement.GetProperty("corrects")[0];
        (reference.GetProperty("ControlNumber").GetString(), reference.GetProperty("Total").GetDecimal()).ShouldBe((control, 69.57m));
    }

    [Fact]
    public async Task It_is_voided_only_while_it_has_no_control_number()
    {
        using var company = await CompanyAsync("outage");
        var waiting = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, waiting.Id);
        await HurryAsync(company, failingForMinutes: 120);
        await RunAsync(api, company);
        (await FiscalStatusAsync(company, waiting)).ShouldBe("contingency");
        await waiting.Correct();

        using var working = await CompanyAsync("accept");
        var assigned = await new DocumentFlows(working).IssueAsync("sales.invoice");
        await TransmitAsync(working, assigned.Id);
        (await working.RefusedAsync("POST", $"/api/v1/sales/invoices/{assigned.Id}/void", new { reason = "Error" }))
            .ShouldBe("sales.invoice.credit_note_required");
    }

    /// <summary>10 USD a 36,123 Bs (tasa de ejemplo), sin IVA por ser exento.</summary>
    [Fact]
    public async Task In_foreign_currency_it_prints_both_amounts_and_marks_what_is_exempt()
    {
        using var company = await CompanyAsync("accept");
        await company.RegisterRatesAsync([new GoldenRate("USD", "official", company.Stock.Today, 36.123m)]);
        await company.Stock.ScalarAsync<int>("UPDATE catalog.products SET tax_category = 've.exempt' WHERE id = @Id RETURNING 1", new { company.Product.Id });

        var sold = await company.SendAsync("POST", "/api/v1/sales/invoices", new
        {
            branchId = company.Branch, partyId = company.Party, warehouseId = company.Stock.A.WarehouseId, currency = "USD",
            payment = new { kind = "credit", creditDays = 30 }, lines = new[] { new { productId = company.Product.Id, quantity = "1", unitPrice = "10" } }, issue = true,
        });
        var invoice = new IssuedDocument(sold.GetProperty("header").GetProperty("id").GetGuid(), "sales.invoice", sold, () => Task.CompletedTask);

        var html = await PrintAsync(company, invoice);
        html.ShouldSatisfyAllConditions(
            () => html.ShouldContain("(E)</td>"),
            () => html.ShouldContain("Total exento, exonerado o no sujeto (E)</td><td class=\"num\">10,00</td><td class=\"num\">361,23</td>"),
            () => html.ShouldNotContain("Base gravable", Case.Sensitive, "Nada de esta factura es gravado."),
            () => html.ShouldContain("10,00 USD"),
            () => html.ShouldContain("361,23 VES"),
            () => html.ShouldContain("36,123 VES"));
    }

    [Fact]
    public async Task A_formal_taxpayer_prints_its_phrase_and_marks_nothing_as_exempt()
    {
        using var company = await CompanyAsync(
            "accept", new SampleCompany { Ext = new Dictionary<string, string> { ["ve.vat_regime"] = "formal" } });
        var html = await PrintAsync(company, await new DocumentFlows(company).IssueAsync("sales.invoice"));

        html.ShouldContain("Contribuyentes Formales del IVA");
        html.ShouldNotContain("(E)</td>");
    }

    [Fact]
    public async Task Without_the_fiscal_address_the_company_does_not_get_the_package()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "ve");
        var stored = (await company.SendAsync("GET", "/api/v1/organization/companies", null)).GetProperty("items").EnumerateArray()
            .Single(c => c.GetProperty("id").GetGuid() == company.Company);

        using var response = await AccessTestData.SendAsync(company.Client, "PUT", $"/api/v1/organization/companies/{company.Company}", new
        {
            legalName = "Empresa", countryCode = "VE", baseCurrency = "VES", taxIdType = "ve_rif", taxId = "J-12345678", localizationPackage = "ve",
            localizationVersion = company.Package.Manifest.Version.ToString(),
            ext = new Dictionary<string, string> { ["ve.vat_regime"] = "ordinary", ["ve.taxpayer_class"] = "regular", ["ve.withholding_agent"] = "no" },
            isActive = true, rowVersion = stored.GetProperty("rowVersion").GetUInt32(),
        });
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeFalse(text);
        text.ShouldContain("ve.fiscal_address");
    }

    // ---- Pasos -------------------------------------------------------------------------------------------------------

    /// <summary>Empresa de un tenant de prueba, con la imprenta simulada activa en ese escenario.</summary>
    private async Task<ConformanceCompany> CompanyAsync(string scenario, SampleCompany? changes = null)
    {
        var company = await ConformanceCompany.CreateAsync(api, "ve", changes);
        var connections = $"/api/v1/localization/fiscal/companies/{company.Company}/connections";
        var id = (await company.SendAsync("POST", connections, new
        {
            provider = "ve_simulated", environment = "simulated", contract = "default", settings = new Dictionary<string, string> { ["ve_scenario"] = scenario },
        })).GetProperty("id").GetGuid();
        await company.SendAsync("POST", $"{connections}/{id}/test", new { });
        await TestConnectionAsync(api, company, id);
        await company.SendAsync("POST", $"{connections}/{id}/activate", new { });
        return company;
    }

    private static async Task AddContactAndAddressAsync(ConformanceCompany company)
    {
        await company.SendAsync("POST", $"/api/v1/parties/{company.Party}/contacts", new { name = "Contacto", email = Customer, isPrimary = true, isActive = true });
        foreach (var (line, isPrimary) in new[] { ("Calle Vieja 9", false), ("Calle del Cliente 1", true) })
        {
            await company.SendAsync(
                "POST", $"/api/v1/parties/{company.Party}/addresses", new { name = line, line, countryCode = "VE", isPrimary, isActive = true });
        }
    }

    private static Task<string> PrintAsync(ConformanceCompany company, IssuedDocument document) => DocumentFlows.WithDocumentAsync(
        company, document.Type, document.Id, async (services, _, found, ct) =>
            WebUtility.HtmlDecode(await services.GetRequiredService<DocumentHtmlRenderer>().RenderAsync(found, "es-CO", 2, ct)));

    private static async Task<JsonElement> DetailAsync(ConformanceCompany company, Guid documentId)
    {
        var found = (await company.SendAsync("GET", $"{Documents}?documentId={documentId}", null)).GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        return await company.SendAsync("GET", $"{Documents}/{found.GetProperty("id").GetString()}", null);
    }

    private static async Task<string> SalesBookAsync(ConformanceCompany company)
    {
        var today = company.Stock.Today;
        using var response = await company.Client.GetAsync(
            $"/api/v1/localization/companies/{company.Company}/legal-reports/ve.sales_book/file?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}&format=detail", Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(text);
        return text;
    }

    private static Task<string> FiscalStatusAsync(ConformanceCompany company, IssuedDocument document) =>
        company.Stock.ScalarAsync<string>("SELECT fiscal_status FROM sales.document WHERE id = @Id", new { document.Id });
}
