using System.Net;
using System.Text.Json;
using Erp.DigitalPrinterSimulator;
using Erp.Documents.Rendering;
using Erp.IntegrationTests.Identity;
using Erp.Localization.VE.Fiscal;
using Erp.Modules.Localization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Erp.LocalizationConformance.FiscalWorkerSteps;

namespace Erp.LocalizationConformance;

/// <summary>
/// El ERP contra la imprenta simulada que corre aparte (ADR-0042), por red de verdad: orden estricto, clave, respuestas perdidas y caídas.
/// Cada prueba enciende la suya, vacía y sin demora.
/// </summary>
public sealed class VenezuelanPrinterSimulatorTests(ConformanceApi api) : IAsyncLifetime
{
    private const string Documents = "/api/v1/localization/fiscal/documents";

    private readonly WebApplication _printer = PrinterSimulatorApp.Build(["--urls", "http://127.0.0.1:0", "--Simulator:File="]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PrinterBook Book => _printer.Services.GetRequiredService<PrinterBook>();

    private PrinterSimulatorOptions Options => api.Api.Services.GetRequiredService<IOptions<PrinterSimulatorOptions>>().Value;

    public async ValueTask InitializeAsync()
    {
        await _printer.StartAsync(Ct);
        Book.Behave(PrinterMode.Normal, delaySeconds: 0);
        Options.Url = _printer.Urls.Single();
    }

    public async ValueTask DisposeAsync()
    {
        Options.Url = null;
        await _printer.DisposeAsync();
    }

    [Fact]
    public async Task One_that_arrives_early_waits_for_the_previous_number_without_counting_as_an_outage()
    {
        using var company = await CompanyAsync();
        var flows = new DocumentFlows(company);
        var (first, second) = (await flows.IssueAsync("sales.invoice"), await flows.IssueAsync("sales.invoice"));

        await TransmitAsync(company, second.Id);
        (await FiscalStatusAsync(company, second)).ShouldBe("issued");
        var waiting = await DetailAsync(company, second);
        waiting.GetProperty("status").GetString().ShouldBe("queued");
        waiting.GetProperty("messages")[0].GetString()!.ShouldContain("SIM-10");
        (await company.Stock.ScalarAsync<bool>(
            "SELECT may_have_arrived OR failing_since IS NOT NULL FROM localization.fiscal_submission WHERE document_id = @Id", new { second.Id })).ShouldBeFalse();

        await TransmitAsync(company, first.Id);
        await HurryAsync(company);
        await RunAsync(api, company);

        (await ControlAsync(company, first)).ShouldBe("00-00000001");
        (await ControlAsync(company, second)).ShouldBe("00-00000002");
        (await FiscalStatusAsync(company, second)).ShouldBe("assigned");
        var html = await DocumentFlows.WithDocumentAsync(company, second.Type, second.Id, async (services, _, found, ct) =>
            WebUtility.HtmlDecode(await services.GetRequiredService<DocumentHtmlRenderer>().RenderAsync(found, "es-CO", 2, ct)));
        html.ShouldContain("00-00000002");
        html.ShouldContain("SIMULADO, SIN VALIDEZ FISCAL");
    }

    [Fact]
    public async Task A_note_goes_with_its_invoice_and_both_share_the_control_numbers()
    {
        using var company = await CompanyAsync();
        var flows = new DocumentFlows(company);
        var invoice = await flows.IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        var note = await flows.CreditAsync(invoice);
        await TransmitAsync(company, note.Id);

        (await ControlAsync(company, invoice)).ShouldBe("00-00000001");
        (await ControlAsync(company, note)).ShouldBe("00-00000002");
    }

    [Fact]
    public async Task While_it_has_no_control_number_the_document_stays_pending()
    {
        using var company = await CompanyAsync();
        Book.Behave(PrinterMode.Normal, delaySeconds: 3600);
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        (await DetailAsync(company, invoice)).GetProperty("status").GetString().ShouldBe("pending");

        Book.Behave(PrinterMode.Normal, delaySeconds: 0);
        await HurryAsync(company);
        await RunAsync(api, company);

        (await ControlAsync(company, invoice)).ShouldBe("00-00000001");
    }

    [Fact]
    public async Task A_lost_answer_does_not_send_the_document_twice()
    {
        using var company = await CompanyAsync();
        Book.Behave(PrinterMode.LostResponse, delaySeconds: 0);
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        (await DetailAsync(company, invoice)).GetProperty("status").GetString().ShouldBe("uncertain");

        await HurryAsync(company);
        await RunAsync(api, company);

        (await ControlAsync(company, invoice)).ShouldBe("00-00000001");
        Book.Latest(10).Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Down_or_switched_off_it_is_tried_again_later(bool answers)
    {
        using var company = await CompanyAsync();
        var url = Options.Url;
        if (answers)
        {
            Book.Behave(PrinterMode.Outage, delaySeconds: 0);
        }
        else
        {
            Options.Url = "http://127.0.0.1:1";
        }

        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        (await company.Stock.ScalarAsync<bool>(
            "SELECT status = 'queued' AND NOT may_have_arrived AND failing_since IS NOT NULL FROM localization.fiscal_submission WHERE document_id = @Id",
            new { invoice.Id })).ShouldBeTrue();

        Options.Url = url;
        Book.Behave(PrinterMode.Normal, delaySeconds: 0);
        await HurryAsync(company);
        await RunAsync(api, company);

        (await ControlAsync(company, invoice)).ShouldBe("00-00000001");
    }

    [Fact]
    public async Task With_the_wrong_key_the_connection_does_not_pass_the_test_and_the_key_is_not_shown()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "ve");
        const string wrong = "clave-equivocada";

        var (route, id) = await ConnectAsync(company, wrong);

        var connection = await company.SendAsync("GET", route, null);
        connection.GetRawText().ShouldContain("localization.ve.printer_key_rejected");
        connection.GetRawText().ShouldNotContain(wrong);
        api.Logs.Lines.ShouldNotContain(line => line.Contains(wrong, StringComparison.Ordinal));
        using var response = await AccessTestData.SendAsync(company.Client, "POST", $"{route}/{id}/activate", new { });
        response.IsSuccessStatusCode.ShouldBeFalse();
    }

    [Fact]
    public async Task Its_page_shows_what_arrived_and_only_changes_from_its_own_forms()
    {
        using var company = await CompanyAsync();
        var invoice = await new DocumentFlows(company).IssueAsync("sales.invoice");
        await TransmitAsync(company, invoice.Id);
        using var browser = new HttpClient { BaseAddress = new Uri(Options.Url!) };

        var page = await browser.GetStringAsync(new Uri("/", UriKind.Relative), Ct);
        page.ShouldContain(invoice.Body.GetProperty("header").GetProperty("number").GetString()!);
        page.ShouldContain("00-00000001");

        using var form = new FormUrlEncodedContent([new("mode", "Outage"), new("delaySeconds", "0")]);
        using var forged = await browser.PostAsync(new Uri("/behavior", UriKind.Relative), form, Ct);
        forged.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        Book.Mode.ShouldBe(PrinterMode.Normal);

        var token = page.Split("name=\"__RequestVerificationToken\" value=\"")[1].Split('"')[0];
        using var real = new FormUrlEncodedContent([new("mode", "Outage"), new("delaySeconds", "5"), new("__RequestVerificationToken", token)]);
        using var changed = await browser.PostAsync(new Uri("/behavior", UriKind.Relative), real, Ct);
        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (Book.Mode, Book.DelaySeconds).ShouldBe((PrinterMode.Outage, 5));
    }

    [Fact]
    public async Task The_default_contract_is_offered_only_when_the_deployment_has_the_credentials()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "ve");
        (await ContractsAsync("ve_simulated")).ShouldBe(["default", "own"], "No pide credenciales.");
        (await ContractsAsync("ve_printer_simulator")).ShouldBe(["own"]);

        var accounts = api.Api.Services.GetRequiredService<IOptions<FiscalOptions>>().Value.Accounts;
        var account = new FiscalOptions.ProviderAccount();
        account.Secrets["ve_printer_key"] = PrinterSimulatorApp.DefaultKey;
        accounts["ve_printer_simulator"] = account;
        try
        {
            (await ContractsAsync("ve_printer_simulator")).ShouldBe(["default", "own"]);
        }
        finally
        {
            accounts.Remove("ve_printer_simulator");
        }

        async Task<string?[]> ContractsAsync(string provider)
        {
            var listed = await company.SendAsync("GET", $"/api/v1/localization/fiscal/companies/{company.Company}/connections", null);
            return
            [
                .. listed.GetProperty("providers").EnumerateArray().Single(p => p.GetProperty("code").GetString() == provider)
                    .GetProperty("contracts").EnumerateArray().Select(c => c.GetString()),
            ];
        }
    }

    // ---- Pasos -------------------------------------------------------------------------------------------------------

    private async Task<ConformanceCompany> CompanyAsync()
    {
        var company = await ConformanceCompany.CreateAsync(api, "ve");
        var (route, id) = await ConnectAsync(company, PrinterSimulatorApp.DefaultKey);
        await company.SendAsync("POST", $"{route}/{id}/activate", new { });
        return company;
    }

    private async Task<(string Route, Guid Id)> ConnectAsync(ConformanceCompany company, string key)
    {
        var route = $"/api/v1/localization/fiscal/companies/{company.Company}/connections";
        var id = (await company.SendAsync("POST", route, new
        {
            provider = "ve_printer_simulator", environment = "simulated", contract = "own", settings = new { },
            secrets = new Dictionary<string, string> { ["ve_printer_key"] = key },
        })).GetProperty("id").GetGuid();
        await company.SendAsync("POST", $"{route}/{id}/test", new { });
        await TestConnectionAsync(api, company, id);
        return (route, id);
    }

    private static async Task<JsonElement> DetailAsync(ConformanceCompany company, IssuedDocument document)
    {
        var found = (await company.SendAsync("GET", $"{Documents}?documentId={document.Id}", null)).GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        return (await company.SendAsync("GET", $"{Documents}/{found.GetProperty("id").GetString()}", null)).GetProperty("rounds")[0];
    }

    private static async Task<string?> ControlAsync(ConformanceCompany company, IssuedDocument document) =>
        (await DetailAsync(company, document)).GetProperty("controlNumber").GetString();

    private static Task<string> FiscalStatusAsync(ConformanceCompany company, IssuedDocument document) =>
        company.Stock.ScalarAsync<string>("SELECT fiscal_status FROM sales.document WHERE id = @Id", new { document.Id });
}
