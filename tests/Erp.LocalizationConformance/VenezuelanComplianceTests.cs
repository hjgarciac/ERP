using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Identity;

namespace Erp.LocalizationConformance;

/// <summary>Libros, archivos para el portal y calendario de Venezuela (ADR-0041), con documentos emitidos por la Api.</summary>
public sealed class VenezuelanComplianceTests(ConformanceApi api)
{
    private const string Purchasing = "/api/v1/purchasing";

    private static readonly string[] Codes = ["ve.purchase_book", "ve.sales_book", "ve.vat_withholdings", "ve.income_withholdings"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_was_withheld_on_purchases_reaches_the_book_and_both_files()
    {
        using var company = await CompanyAsync();
        await company.Stock.ScalarAsync<int>("UPDATE catalog.products SET withholding_category = 've.services' WHERE id = @Id RETURNING 1", new { company.Product.Id });
        var invoice = await PurchaseAsync(company, "F-100", "1000", "00-123");
        await company.SendAsync("POST", $"{Purchasing}/withholding-certificates", new
        {
            branchId = company.Branch, supplierId = company.Party, taxCode = "ret_iva", documentIds = new[] { invoice, await CreditAsync(company, invoice, "NC-5", "250") },
        });
        var voided = await company.SendAsync("POST", $"{Purchasing}/withholding-certificates", new
        {
            branchId = company.Branch, supplierId = company.Party, taxCode = "ret_iva", documentIds = new[] { await PurchaseAsync(company, "F-101", "10", null) },
        });
        await company.SendAsync("POST", $"{Purchasing}/withholding-certificates/{Id(voided)}/void", new { reason = "Error" });
        var (today, month) = (company.Stock.Today, company.Stock.Today.ToString("yyyyMM", CultureInfo.InvariantCulture));

        var lines = (await DownloadAsync(company, "ve.vat_withholdings", "txt", "text/plain")).Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split('\t')).ToList();

        // El RIF va con su dígito de verificación, que nadie escribió.
        lines.Select(l => string.Join('|', l)).ShouldBe(
        [
            $"J123456784|{month}|{today:yyyy-MM-dd}|C|01|J876543213|F-100|00-123|1160.00|1000.00|120.00|0|{month}00000001|0.00|16.00|0",
            $"J123456784|{month}|{today:yyyy-MM-dd}|C|03|J876543213|NC-5|0|290.00|250.00|30.00|F-100|{month}00000001|0.00|16.00|0",
        ], "El comprobante anulado no se declara.");

        var payments = XDocument.Parse(await DownloadAsync(company, "ve.income_withholdings", "xml", "application/xml")).Descendants("DetalleRetencion").ToList();
        payments.Select(p => (p.Element("NumeroFactura")!.Value, p.Element("CodigoConcepto")!.Value, p.Element("MontoOperacion")!.Value, p.Element("PorcentajeRetencion")!.Value))
            .ShouldBe([("F100", "055", "750.00", "2.00"), ("F101", "055", "10.00", "2.00")], ignoreOrder: true);

        var book = Rows(await DownloadAsync(company, "ve.purchase_book", "detail", "text/csv"));
        book.Skip(1).Select(r => (r[2], r[3], r[5], r[6], r[11], r[13], r[14])).ShouldBe(
        [
            ("Nota de crédito", "NC-5", "", "F-100", "-250,00", "-30,00", $"{month}00000001"),
            ("Factura", "F-100", "00-123", "", "1000,00", "120,00", $"{month}00000001"),
            ("Factura", "F-101", "", "", "10,00", "0,00", ""),
        ], ignoreOrder: true);
    }

    [Fact]
    public async Task The_sales_book_has_notes_voided_invoices_and_what_the_customer_withheld()
    {
        using var company = await CompanyAsync();
        var flows = new DocumentFlows(company);
        var (invoice, voided) = (await flows.IssueAsync("sales.invoice"), await flows.IssueAsync("sales.invoice"));
        await voided.Correct();
        await flows.CreditAsync(invoice);
        var other = await flows.IssueAsync("sales.invoice");
        var item = (await company.SendAsync("GET", $"/api/v1/receivables/receivable/items?documentId={other.Id}", null)).GetProperty("items")[0];
        await company.SendAsync("POST", "/api/v1/receivables/withholdings", new
        {
            branchId = company.Branch, partyId = company.Party, taxCode = "ret_iva", number = "20270100000045", certificateDate = company.Stock.Today,
            lines = new[] { new { itemId = item.GetProperty("id").GetGuid(), taxBase = "3.2", amount = "2.4" } },
        });

        var rows = Rows(await DownloadAsync(company, "ve.sales_book", "detail", "text/csv")).Skip(1).ToList();
        string?[] numbers = [Number(invoice), Number(voided), Number(other)];

        rows.Count.ShouldBe(4);
        rows.Where(r => r[2] == "Nota de crédito").ShouldHaveSingleItem()[6].ShouldBe(numbers[0]);
        var zero = rows.Single(r => r[3] == numbers[1] && r[2] != "Nota de crédito");
        (zero[2], zero[9]).ShouldBe(("Factura (anulada)", "0,00"));
        var withheld = rows.Single(r => r[3] == numbers[2] && r[2] == "Factura");
        (withheld[^2], withheld[^1]).ShouldBe(("2,40", "20270100000045"));

        // Lo facturado menos la nota que lo devuelve: queda la otra factura.
        var summary = Rows(await DownloadAsync(company, "ve.sales_book", "summary", "text/csv"));
        var stored = await company.Stock.ScalarAsync<decimal>("SELECT tax_total FROM sales.document WHERE id = @Id", new { other.Id });
        summary.Single(r => r[0] == "Total")[2].ShouldBe(stored.ToString("F2", CultureInfo.InvariantCulture).Replace('.', ','));
    }

    [Fact]
    public async Task The_calendar_follows_the_check_digit_of_the_company()
    {
        using var company = await CompanyAsync();

        var calendar = await company.SendAsync("GET", $"{Route(company)}/fiscal-calendar?from=2027-01-01&to=2027-01-31", null);

        calendar.GetProperty("items").EnumerateArray().Select(i => (i.GetProperty("name").GetString(), i.GetProperty("dueDate").GetString())).ShouldBe(
        [
            ("IVA, anticipo de ISLR e IGTF (quincenal)", "2027-01-15"), ("Retenciones de IVA (quincenal)", "2027-01-15"),
            ("Retenciones de ISLR (mensual)", "2027-01-15"), ("IVA, anticipo de ISLR e IGTF (quincenal)", "2027-01-28"),
            ("Retenciones de IVA (quincenal)", "2027-01-28"),
        ], ignoreOrder: true, "El RIF termina en 4: su dígito de verificación.");
    }

    [Fact]
    public async Task Without_permission_or_from_another_tenant_there_is_no_book_nor_file()
    {
        using var company = await CompanyAsync();
        using var stranger = await CompanyAsync();
        await PurchaseAsync(company, "F-SECRETA", "1000", null);
        using var member = api.Api.ClientFor(await IdentityTestData.CreateUserAsync(api.Database.AppServices, company.Stock.TenantId));
        foreach (var code in Codes)
        {
            var route = $"{Route(company)}/legal-reports/{code}/file?{Period(company)}&format=detail";
            await AccessTestData.ShouldFailAsync(await member.GetAsync(route, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
            using var foreign = await stranger.Client.GetAsync(route, Ct);
            foreign.StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
        }

        (await DownloadAsync(stranger, "ve.purchase_book", "detail", "text/csv")).ShouldNotContain("F-SECRETA");
        using var nothing = await stranger.Client.GetAsync($"{Route(stranger)}/legal-reports/ve.vat_withholdings/file?{Period(stranger)}", Ct);
        (nothing.StatusCode, JsonDocument.Parse(await nothing.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("code").GetString())
            .ShouldBe((HttpStatusCode.Conflict, "localization.report.empty"));
    }

    private async Task<ConformanceCompany> CompanyAsync()
    {
        var company = await ConformanceCompany.CreateAsync(
            api, "ve", new SampleCompany { Ext = new Dictionary<string, string> { ["ve.taxpayer_class"] = "special" } });
        await company.SendAsync("POST", "/api/v1/organization/numbering-series", new
        {
            branchId = company.Branch, documentType = "purchasing.withholding_certificate", code = "RET", prefix = "", rangeFrom = 1,
            validFrom = company.Stock.Today.AddDays(-1), isFiscal = false, isActive = true, numberPeriod = "year_month", numberDigits = 8,
        });
        return company;
    }

    private static async Task<Guid> PurchaseAsync(ConformanceCompany company, string number, string price, string? control) =>
        Id(await company.SendAsync("POST", $"{Purchasing}/invoices", new
        {
            branchId = company.Branch, supplierId = company.Party, warehouseId = company.Stock.A.WarehouseId, supplierNumber = number, controlNumber = control,
            lines = new[] { new { productId = company.Product.Id, quantity = "1", unitPrice = price } }, issue = true,
        }));

    private static async Task<Guid> CreditAsync(ConformanceCompany company, Guid invoice, string number, string price)
    {
        var line = (await company.SendAsync("GET", $"{Purchasing}/invoices/{invoice}", null)).GetProperty("lines")[0].GetProperty("id").GetGuid();
        return Id(await company.SendAsync("POST", $"{Purchasing}/credit-notes/from-invoice", new
        {
            invoiceId = invoice, supplierNumber = number, reason = "Descuento",
            lines = new[] { new { invoiceLineId = line, quantity = "1", unitPrice = price } }, issue = true,
        }));
    }

    private static async Task<string> DownloadAsync(ConformanceCompany company, string code, string format, string contentType)
    {
        using var response = await company.Client.GetAsync($"{Route(company)}/legal-reports/{code}/file?{Period(company)}&format={format}", Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        response.Content.Headers.ContentType!.MediaType.ShouldBe(contentType);
        return text.TrimStart('\uFEFF');
    }

    /// <summary>La quincena de hoy.</summary>
    private static string Period(ConformanceCompany company)
    {
        var today = company.Stock.Today;
        var first = new DateOnly(today.Year, today.Month, today.Day <= 15 ? 1 : 16);
        var last = today.Day <= 15 ? first.AddDays(14) : new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
        return $"from={first:yyyy-MM-dd}&to={last:yyyy-MM-dd}";
    }

    private static List<string[]> Rows(string csv) => [.. csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split(';'))];

    private static string Route(ConformanceCompany company) => $"/api/v1/localization/companies/{company.Company}";

    private static Guid Id(JsonElement document) => document.GetProperty("header").GetProperty("id").GetGuid();

    private static string? Number(IssuedDocument document) => document.Body.GetProperty("header").GetProperty("number").GetString();
}
