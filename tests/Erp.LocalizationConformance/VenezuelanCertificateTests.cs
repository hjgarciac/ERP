using System.Globalization;
using System.Net;
using System.Text.Json;
using Erp.BuildingBlocks.Accounting;
using Erp.Documents.Rendering;
using Erp.Documents.States;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Identity;
using Erp.Modules.Purchasing;
using Erp.Modules.Receivables;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.LocalizationConformance;

/// <summary>Comprobantes de retención: el que se entrega al proveedor y el que entrega el cliente (ADR-0040). Hoy solo los pide Venezuela.</summary>
public sealed class VenezuelanCertificateTests(ConformanceApi api)
{
    private const string Certificates = "/api/v1/purchasing/withholding-certificates";
    private const string Received = "/api/v1/receivables/withholdings";
    private const string CertificateType = "purchasing.withholding_certificate";

    private static readonly SampleCompany Special = new() { Ext = new Dictionary<string, string> { ["ve.taxpayer_class"] = "special" } };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_certificate_documents_what_was_withheld_and_is_voided_to_issue_it_again()
    {
        using var company = await CompanyAsync();
        var invoice = await PurchaseAsync(company, "1000", control: "00-123");
        var payable = await PayableAsync(company, invoice);

        var pending = (await company.SendAsync("GET", $"{Certificates}/pending?supplierId={company.Party}", null)).GetProperty("items")
            .EnumerateArray().ShouldHaveSingleItem();
        (pending.GetProperty("documentId").GetGuid(), pending.GetProperty("controlNumber").GetString()).ShouldBe((invoice, "00-123"));
        var tax = pending.GetProperty("taxes").EnumerateArray().ShouldHaveSingleItem();
        (Text(tax, "taxCode"), Number(tax, "withheld")).ShouldBe(("ret_iva", 120m));

        var issued = await IssueAsync(company, invoice);
        var (header, line) = (issued.GetProperty("header"), issued.GetProperty("lines").EnumerateArray().ShouldHaveSingleItem());
        var month = company.Stock.Today.ToString("yyyyMM", CultureInfo.InvariantCulture);
        (Text(header, "status"), Text(header, "number"), Number(header, "total"), Text(header, "currency"))
            .ShouldBe(("issued", month + "00000001", 120m, "VES"), "El número lleva el periodo y ocho cifras.");
        (Text(line, "controlNumber"), Number(line, "documentTotal"), Number(line, "taxBase"), Number(line, "rate"), Number(line, "withheld"))
            .ShouldBe(("00-123", 1160m, 160m, 75m, 120m));
        (await PendingAsync(company)).ShouldBeEmpty();
        (await PayableAsync(company, invoice)).ShouldBe(payable, "Lo retenido ya se había descontado al registrar la factura.");

        (await PrintAsync(company, header)).ShouldSatisfyAllConditions(
            html => html.ShouldContain("<h1>Comprobante de retención</h1>"),
            html => html.ShouldContain(month + "00000001"),
            html => html.ShouldContain("IVA 16 %: 1.000,00 / 160,00"),
            html => html.ShouldContain("00-123"),
            html => html.ShouldContain("120,00 VES"),
            html => html.ShouldContain("Documento de prueba, sin validez fiscal."),
            html => html.ShouldNotContain("localization."),
            html => html.ShouldNotContain("purchasing."));
        (await CodeAsync(company.Client, "GET", $"{Certificates}/{Id(header)}/pdf", HttpStatusCode.NotFound)).ShouldBe("purchasing.certificate.pdf_not_ready");
        (await CodeAsync(company.Client, "POST", Certificates, HttpStatusCode.Conflict, Body(company, invoice)))
            .ShouldBe("purchasing.certificate.already_certified");

        var voided = await company.SendAsync("POST", $"{Certificates}/{Id(header)}/void", new { reason = "Error en la fecha" });
        (Text(voided.GetProperty("header"), "status"), Text(voided, "statusReason")).ShouldBe(("voided", "Error en la fecha"));
        (await PendingAsync(company)).ShouldBe([invoice]);
        Text((await IssueAsync(company, invoice)).GetProperty("header"), "number").ShouldBe(month + "00000002", "El número anulado no se repite.");
        var listed = (await company.SendAsync("GET", $"{Certificates}?taxCode=ret_iva&supplierId={company.Party}", null)).GetProperty("items");
        listed.EnumerateArray().Select(c => Text(c, "status")).ShouldBe(["issued", "voided"]);
    }

    [Fact]
    public async Task A_credit_note_subtracts_and_while_certified_it_cannot_be_voided()
    {
        using var company = await CompanyAsync();
        var invoice = await PurchaseAsync(company, "1000");
        var line = (await company.SendAsync("GET", $"/api/v1/purchasing/invoices/{invoice}", null)).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var credit = Id((await company.SendAsync("POST", "/api/v1/purchasing/credit-notes/from-invoice", new
        {
            invoiceId = invoice, supplierNumber = NewNumber(), reason = "Descuento",
            lines = new[] { new { invoiceLineId = line, quantity = "1", unitPrice = "250" } }, issue = true,
        })).GetProperty("header"));

        (await CodeAsync(company.Client, "POST", Certificates, HttpStatusCode.BadRequest, Body(company, credit)))
            .ShouldBe("purchasing.certificate.total_invalid", "Una nota sola no retiene nada.");
        Number((await IssueAsync(company, invoice, credit)).GetProperty("header"), "total").ShouldBe(90m, "120 de la factura menos 30 de la nota.");

        var refused = await DocumentFlows.WithDocumentAsync(company, "purchasing.credit_note", credit, (_, engine, d, ct) =>
            engine.TransitionAsync(d.Id, DocumentTrack.Lifecycle, DocumentStates.Void, "Conformidad", ct));
        refused.Error.Code.ShouldBe("purchasing.certificate.source_certified");
    }

    [Fact]
    public async Task A_foreign_invoice_is_certified_in_the_currency_of_the_company()
    {
        using var company = await CompanyAsync();
        await company.RegisterRatesAsync([new GoldenRate("USD", "official", company.Stock.Today, 900.5m)]);

        var issued = await IssueAsync(company, await PurchaseAsync(company, "100", currency: "USD"));

        var line = issued.GetProperty("lines")[0];
        (Number(line, "documentTotal"), Number(line, "taxBase"), Number(line, "withheld")).ShouldBe((104_458m, 14_408m, 10_806m), "116, 16 y 12 dólares.");
    }

    [Fact]
    public async Task Certifying_the_same_invoice_at_once_only_issues_one_certificate()
    {
        using var company = await CompanyAsync();
        var (first, second) = (await PurchaseAsync(company, "1000"), await PurchaseAsync(company, "500"));

        // Unos en un orden y otros en el contrario: no se deben bloquear entre sí.
        var codes = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => TryAsync(
            company.Client, "POST", Certificates, i % 2 == 0 ? Body(company, first, second) : Body(company, second, first))));

        codes.Count(c => c.Status == HttpStatusCode.Created).ShouldBe(1);
        codes.Where(c => c.Status != HttpStatusCode.Created).ShouldAllBe(c => c.Code == "purchasing.certificate.already_certified");
        (await company.Stock.ScalarAsync<int>("SELECT count(*)::int FROM purchasing.document WHERE document_type = @CertificateType", new { CertificateType }))
            .ShouldBe(1, "Los rechazados no dejan borradores.");
    }

    [Fact]
    public async Task What_a_certificate_cannot_cover_is_refused()
    {
        using var company = await CompanyAsync();
        var invoice = await PurchaseAsync(company, "1000");

        foreach (var (taxCode, documents, code) in new[]
                 {
                     ("iva", new[] { invoice }, "tax_invalid"), ("ret_islr", new[] { invoice }, "source_invalid"),
                     ("ret_iva", new[] { invoice, Guid.CreateVersion7() }, "source_invalid"),
                 })
        {
            (await CodeAsync(company.Client, "POST", Certificates, HttpStatusCode.BadRequest, new
            {
                branchId = company.Branch, supplierId = company.Party, taxCode, documentIds = documents,
            })).ShouldBe("purchasing.certificate." + code);
        }
    }

    [Fact]
    public async Task What_a_customer_withheld_pays_its_invoice_and_voiding_it_brings_the_debt_back()
    {
        using var company = await CompanyAsync();
        var item = await SaleItemAsync(company);
        var debt = Number(item, "balance");

        var registered = await company.SendAsync("POST", Received, ReceivedBody(company, item, "20261200000045", "9.6", "7.2"));

        var header = registered.GetProperty("header");
        (Text(header, "status"), Text(header, "number"), Number(header, "amount")).ShouldBe(("registered", "20261200000045", 7.2m));
        (await BalanceAsync(company, item)).ShouldBe(debt - 7.2m);
        (await CodeAsync(company.Client, "POST", Received, HttpStatusCode.Conflict, ReceivedBody(company, item, "20261200000045", "9.6", "7.2")))
            .ShouldBe("receivables.withholding.number_taken");
        (await CodeAsync(company.Client, "POST", Received, HttpStatusCode.Conflict, ReceivedBody(company, item, "OTRO", "99999", "99999")))
            .ShouldBe("receivables.application.exceeds_balance");
        (await AccountedAsync(company)).ShouldBe([7.2m, -7.2m]);

        var voided = await company.SendAsync("POST", $"{Received}/{Id(header)}/void", new { reason = "Era de otro cliente" });
        Text(voided.GetProperty("header"), "status").ShouldBe("voided");
        (await BalanceAsync(company, item)).ShouldBe(debt);
        (await AccountedAsync(company)).ShouldBe([7.2m, -7.2m, -7.2m, 7.2m], ignoreOrder: true);
        (await CodeAsync(company.Client, "POST", $"{Received}/{Id(header)}/void", HttpStatusCode.Conflict, new { reason = "x" }))
            .ShouldBe("receivables.withholding.voided");
        await company.SendAsync("POST", Received, ReceivedBody(company, item, "20261200000045", "9.6", "7.2"));
    }

    [Fact]
    public async Task Registering_the_same_received_certificate_at_once_pays_the_invoice_once()
    {
        using var company = await CompanyAsync();
        var item = await SaleItemAsync(company);

        var codes = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => TryAsync(
            company.Client, "POST", Received, ReceivedBody(company, item, "IGUAL", "9.6", "7.2"))));

        codes.Count(c => c.Status == HttpStatusCode.Created).ShouldBe(1);
        codes.Where(c => c.Status != HttpStatusCode.Created).ShouldAllBe(c => c.Code == "receivables.withholding.number_taken");
        (await BalanceAsync(company, item)).ShouldBe(Number(item, "balance") - 7.2m);
    }

    [Fact]
    public async Task Voiding_a_received_certificate_twice_at_once_gives_the_debt_back_once()
    {
        using var company = await CompanyAsync();
        var item = await SaleItemAsync(company);
        var id = Id((await company.SendAsync("POST", Received, ReceivedBody(company, item, "DOBLE", "9.6", "7.2"))).GetProperty("header"));

        var codes = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => TryAsync(company.Client, "POST", $"{Received}/{id}/void", new { reason = "x" })));

        codes.Count(c => c.Status == HttpStatusCode.OK).ShouldBe(1);
        (await BalanceAsync(company, item)).ShouldBe(Number(item, "balance"));
    }

    [Fact]
    public async Task Each_action_needs_its_permission_and_reading_alone_does_not_write()
    {
        using var company = await CompanyAsync();
        var (invoice, item) = (await PurchaseAsync(company, "1000"), await SaleItemAsync(company));
        var certificate = Id((await IssueAsync(company, invoice)).GetProperty("header"));
        var received = Id((await company.SendAsync("POST", Received, ReceivedBody(company, item, "PERMISO", "9.6", "7.2"))).GetProperty("header"));
        (string Method, string Route, object? Body)[] reads =
        [
            ("GET", Certificates, null), ("GET", $"{Certificates}/options", null), ("GET", $"{Certificates}/{certificate}", null),
            ("GET", Received, null), ("GET", $"{Received}/options", null), ("GET", $"{Received}/{received}", null),
        ];
        (string Method, string Route, object? Body)[] others =
        [
            ("GET", $"{Certificates}/pending", null), ("POST", Certificates, Body(company, invoice)),
            ("POST", $"{Certificates}/{certificate}/void", new { reason = "x" }),
            ("POST", Received, ReceivedBody(company, item, "NUEVO", "9.6", "7.2")), ("POST", $"{Received}/{received}/void", new { reason = "x" }),
        ];

        using var nobody = await MemberAsync(company);
        foreach (var (method, route, body) in reads.Concat(others).Append(("GET", $"{Certificates}/{certificate}/pdf", null)))
        {
            (await TryAsync(nobody, method, route, body)).Status.ShouldBe(HttpStatusCode.Forbidden, $"{method} {route}");
        }

        using var reader = await MemberAsync(company, PurchasingPermissions.CertificateRead, ReceivablesPermissions.WithholdingRead);
        foreach (var (method, route, body) in reads)
        {
            (await TryAsync(reader, method, route, body)).Status.ShouldBe(HttpStatusCode.OK, $"{method} {route}");
        }

        foreach (var (method, route, body) in others)
        {
            (await TryAsync(reader, method, route, body)).Status.ShouldBe(HttpStatusCode.Forbidden, $"{method} {route}");
        }
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_touches_them()
    {
        using var company = await CompanyAsync();
        using var other = await CompanyAsync();
        var (invoice, item) = (await PurchaseAsync(company, "1000"), await SaleItemAsync(company));
        var certificate = Id((await IssueAsync(company, invoice)).GetProperty("header"));
        var received = Id((await company.SendAsync("POST", Received, ReceivedBody(company, item, "AJENO", "9.6", "7.2"))).GetProperty("header"));
        var pending = await PurchaseAsync(company, "10");

        foreach (var route in new[] { $"{Certificates}/{certificate}", $"{Certificates}/{certificate}/pdf", $"{Received}/{received}" })
        {
            (await TryAsync(other.Client, "GET", route, null)).Status.ShouldBe(HttpStatusCode.NotFound, route);
        }

        foreach (var route in new[] { $"{Certificates}/{certificate}/void", $"{Received}/{received}/void" })
        {
            (await TryAsync(other.Client, "POST", route, new { reason = "x" })).Status.ShouldBe(HttpStatusCode.NotFound, route);
        }

        foreach (var route in new[] { Certificates, $"{Certificates}/pending", Received })
        {
            (await other.SendAsync("GET", route, null)).GetProperty("items").GetArrayLength().ShouldBe(0, route);
        }

        (await CodeAsync(other.Client, "POST", Certificates, HttpStatusCode.BadRequest, Body(other, pending))).ShouldBe("purchasing.certificate.source_invalid");
        (await CodeAsync(other.Client, "POST", Received, HttpStatusCode.BadRequest, ReceivedBody(other, item, "N", "9.6", "7.2")))
            .ShouldBe("receivables.application.item_mismatch");
    }

    [Fact]
    public async Task Only_who_works_in_a_country_that_uses_them_finds_them()
    {
        string[] screens = ["purchasing.withholding_certificates", "receivables.withholdings"];
        using var venezuela = await CompanyAsync();
        (await MenuAsync(venezuela)).Intersect(screens).Count().ShouldBe(2);
        (await NumberedAsync(venezuela)).ShouldContain(CertificateType);
        (await venezuela.SendAsync("GET", $"{Certificates}/options", null)).GetProperty("companies")[0].GetProperty("taxes").EnumerateArray()
            .Select(t => (Text(t, "code"), Text(t, "name"))).ShouldBe([("ret_iva", "Retención de IVA"), ("ret_islr", "Retención de ISLR")], ignoreOrder: true);

        (await UsesCertificatesAsync(venezuela)).ShouldBeTrue();

        using var colombia = await ConformanceCompany.CreateAsync(api, "co");
        (await UsesCertificatesAsync(colombia)).ShouldBeFalse("Sus compras no piden número de control.");
        (await MenuAsync(colombia)).Intersect(screens).ShouldBeEmpty();
        (await NumberedAsync(colombia)).ShouldNotContain(CertificateType);
        (await colombia.SendAsync("GET", $"{Received}/options", null)).GetProperty("companies").GetArrayLength().ShouldBe(0);
        var item = await SaleItemAsync(colombia);
        (await CodeAsync(colombia.Client, "POST", Received, HttpStatusCode.BadRequest, ReceivedBody(colombia, item, "1", "9.6", "7.2")))
            .ShouldBe("receivables.withholding.tax_invalid");
    }

    private async Task<ConformanceCompany> CompanyAsync()
    {
        var company = await ConformanceCompany.CreateAsync(api, "ve", Special);
        await company.SendAsync("POST", "/api/v1/organization/numbering-series", new
        {
            branchId = company.Branch, documentType = CertificateType, code = "RET", prefix = "", rangeFrom = 1, validFrom = company.Stock.Today.AddDays(-1), isFiscal = false,
            isActive = true, numberPeriod = "year_month", numberDigits = 8,
        });
        return company;
    }

    private static async Task<Guid> PurchaseAsync(ConformanceCompany company, string price, string? control = null, string? currency = null) =>
        Id((await company.SendAsync("POST", "/api/v1/purchasing/invoices", new
        {
            branchId = company.Branch, supplierId = company.Party, warehouseId = company.Stock.A.WarehouseId, currency, supplierNumber = NewNumber(),
            controlNumber = control, lines = new[] { new { productId = company.Product.Id, quantity = "1", unitPrice = price } }, issue = true,
        })).GetProperty("header"));

    private static object Body(ConformanceCompany company, params Guid[] documents) =>
        new { branchId = company.Branch, supplierId = company.Party, taxCode = "ret_iva", documentIds = documents };

    private static Task<JsonElement> IssueAsync(ConformanceCompany company, params Guid[] documents) =>
        company.SendAsync("POST", Certificates, Body(company, documents));

    private static async Task<List<Guid>> PendingAsync(ConformanceCompany company) =>
        [.. (await company.SendAsync("GET", $"{Certificates}/pending?taxCode=ret_iva", null)).GetProperty("items").EnumerateArray()
            .Select(d => d.GetProperty("documentId").GetGuid())];

    private static async Task<decimal> PayableAsync(ConformanceCompany company, Guid document) => Number(
        (await company.SendAsync("GET", $"/api/v1/receivables/payable/items?documentId={document}", null)).GetProperty("items")[0], "balance");

    private static Task<string> PrintAsync(ConformanceCompany company, JsonElement header) => DocumentFlows.WithDocumentAsync(
        company, CertificateType, Id(header), async (services, _, document, ct) =>
            WebUtility.HtmlDecode(await services.GetRequiredService<DocumentHtmlRenderer>().RenderAsync(document, "es-CO", 2, ct)));

    /// <summary>La partida de una factura de venta emitida.</summary>
    private static async Task<JsonElement> SaleItemAsync(ConformanceCompany company)
    {
        var sale = await new DocumentFlows(company).IssueAsync("sales.invoice");
        return (await company.SendAsync("GET", $"/api/v1/receivables/receivable/items?documentId={sale.Id}", null)).GetProperty("items")[0];
    }

    private static object ReceivedBody(ConformanceCompany company, JsonElement item, string number, string taxBase, string amount) => new
    {
        branchId = company.Branch, partyId = company.Party, taxCode = "ret_iva", number, certificateDate = company.Stock.Today,
        lines = new[] { new { itemId = Id(item), taxBase, amount } },
    };

    private static async Task<decimal> BalanceAsync(ConformanceCompany company, JsonElement item) => Number(
        (await company.SendAsync("GET", $"/api/v1/receivables/receivable/items/{Id(item)}", null)).GetProperty("item"), "balance");

    private static Task<List<decimal>> AccountedAsync(ConformanceCompany company) => company.InScopeAsync(async (services, ct) =>
    {
        var (from, to) = (company.Stock.Today.AddDays(-1), company.Stock.Today.AddDays(1));
        var movements = new List<AccountingMovement>();
        foreach (var source in services.GetServices<IAccountingMovementSource>().Where(s => s.Source == "receivables"))
        {
            movements.AddRange(await source.ListAsync(company.Company, from, to, ct));
        }

        return movements.Where(m => m.DocumentType.StartsWith("receivables.withholding_received", StringComparison.Ordinal))
            .Select(m => m.Debit - m.Credit).ToList();
    });

    private static async Task<List<string?>> MenuAsync(ConformanceCompany company) =>
        [.. (await company.SendAsync("GET", "/api/v1/me/menu", null)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("code").GetString())];

    private static async Task<bool> UsesCertificatesAsync(ConformanceCompany company) =>
        (await company.SendAsync("GET", "/api/v1/organization/context", null)).GetProperty("companies").EnumerateArray()
            .Single(c => Id(c) == company.Company).GetProperty("usesCertificates").GetBoolean();

    private static async Task<List<string?>> NumberedAsync(ConformanceCompany company) =>
        [.. (await company.SendAsync("GET", "/api/v1/organization/options", null)).GetProperty("documentTypes").EnumerateArray().Select(t => t.GetString())];

    private async Task<HttpClient> MemberAsync(ConformanceCompany company, params string[] permissions)
    {
        var user = await IdentityTestData.CreateUserAsync(api.Database.AppServices, company.Stock.TenantId);
        if (permissions.Length > 0)
        {
            var role = await AccessTestData.CreateRoleAsync(company.Client, "Lector " + user.Id.ToString("N")[^8..], permissions);
            await AccessTestData.AssignAsync(company.Client, user.Id, role.Id);
        }

        return api.Api.ClientFor(user);
    }

    private static async Task<string> CodeAsync(HttpClient client, string method, string route, HttpStatusCode status, object? body = null)
    {
        var (found, code) = await TryAsync(client, method, route, body);
        found.ShouldBe(status, code);
        return code;
    }

    /// <summary>El estado y, si falló, su código.</summary>
    private static async Task<(HttpStatusCode Status, string Code)> TryAsync(HttpClient client, string method, string route, object? body)
    {
        using var response = await AccessTestData.SendAsync(client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, response.IsSuccessStatusCode || text.Length == 0
            ? string.Empty
            : JsonDocument.Parse(text).RootElement.TryGetProperty("code", out var code) ? code.GetString()! : text);
    }

    private static string NewNumber() => Guid.CreateVersion7().ToString("N")[^12..];

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static string? Text(JsonElement element, string field) => element.GetProperty(field).GetString();

    private static decimal Number(JsonElement item, string field) => item.GetProperty(field) is { ValueKind: JsonValueKind.Number } number
        ? number.GetDecimal()
        : decimal.Parse(item.GetProperty(field).GetString()!, CultureInfo.InvariantCulture);
}
