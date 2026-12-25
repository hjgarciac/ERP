using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Identity;
using Erp.Documents.Rendering;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.LocalizationConformance;

/// <summary>Reportes legales, calendario, impresión y conservación de Colombia, con documentos emitidos por la Api.</summary>
public sealed class ColombianComplianceTests(ConformanceApi api)
{
    private static readonly string[] Formats = ["example_payments", "example_income"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_year_of_documents_is_exported_with_the_amounts_that_were_stored()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "co");
        var flows = new DocumentFlows(company);
        // Las fechas se fijan aquí: los formatos de ejemplo son de 2026 y la prueba corre cualquier día.
        var bought = await flows.IssueAsync("purchasing.invoice");
        await MoveAsync("purchasing", bought.Id, "2026-01-01");
        var support = await flows.IssueAsync("purchasing.support_document");
        await MoveAsync("purchasing", support.Id, "2026-12-31");
        var previous = await flows.IssueAsync("purchasing.invoice");
        await MoveAsync("purchasing", previous.Id, "2025-12-31");
        var sold = await flows.IssueAsync("sales.invoice");
        await MoveAsync("sales", sold.Id, "2026-06-30");

        var reports = await company.SendAsync("GET", $"{Route(company)}/legal-reports?year=2026", null);
        reports.EnumerateArray().Select(r => r.GetProperty("code").GetString()).ShouldBe(["co.exogenous", "co.withholdings", "co.generated_taxes"], ignoreOrder: true);
        var exogenous = reports.EnumerateArray().Single(r => r.GetProperty("code").GetString() == "co.exogenous");
        (exogenous.GetProperty("name").GetString(), exogenous.GetProperty("period").GetString()).ShouldBe(("Información exógena", "year"));
        exogenous.GetProperty("formats").EnumerateArray().Select(f => f.GetProperty("code").GetString()).ShouldBe(Formats, ignoreOrder: true);

        var payments = await DownloadAsync(company, "co.exogenous/file?year=2026&format=example_payments");
        var net = await company.Stock.ScalarAsync<decimal>(
            "SELECT sum(net_total * exchange_rate) FROM purchasing.document WHERE id = ANY(@Ids)", new { Ids = new[] { bought.Id, support.Id } });
        Sum(payments, "Pago o abono en cuenta").ShouldBe(decimal.Round(net, 0, MidpointRounding.AwayFromZero), 1m);
        payments.Skip(1).ShouldAllBe(r => r[4] == "Tercero co");

        var income = await DownloadAsync(company, "co.exogenous/file?year=2026&format=example_income");
        var soldNet = await company.Stock.ScalarAsync<decimal>("SELECT net_total FROM sales.document WHERE id = @Id", new { sold.Id });
        Sum(income, "Ingresos").ShouldBe(decimal.Round(soldNet, 0, MidpointRounding.AwayFromZero), 1m);

        var taxes = await DownloadAsync(company, "co.generated_taxes/file?from=2026-06-01&to=2026-06-30&format=detail");
        taxes.Count.ShouldBeGreaterThan(1);
        taxes.Skip(1).ShouldAllBe(r => r.Contains(sold.Body.GetProperty("header").GetProperty("number").GetString()!));
        (await DownloadAsync(company, "co.generated_taxes/file?from=2026-07-01&to=2026-07-31&format=detail")).Count.ShouldBe(1, "Solo los títulos.");
    }

    [Theory]
    [InlineData("co.nope/file?year=2026", "localization.report.not_found")]
    [InlineData("co.exogenous/file?year=2026", "localization.report.format_required")]
    [InlineData("co.exogenous/file?year=2031&format=example_payments", "localization.report.format_not_found")]
    [InlineData("co.exogenous/file?from=2026-01-01&to=2026-12-31&format=example_payments", "localization.report.period_invalid")]
    [InlineData("co.withholdings/file?from=2026-02-01&to=2026-01-01&format=detail", "localization.report.period_invalid")]
    [InlineData("co.withholdings/file?from=2025-01-01&to=2026-12-31&format=detail", "localization.report.period_too_long")]
    public async Task A_report_that_cannot_be_made_says_why(string request, string error)
    {
        var company = await api.CompanyAsync("co");

        (await CodeAsync(company, $"{Route(company)}/legal-reports/{request}")).ShouldBe(error);
    }

    [Fact]
    public async Task The_calendar_shows_the_deadlines_of_the_company_and_how_many_days_are_left()
    {
        var company = await api.CompanyAsync("co");

        var calendar = await company.SendAsync("GET", $"{Route(company)}/fiscal-calendar?from=2027-01-01&to=2027-12-31", null);

        var today = DateOnly.Parse(calendar.GetProperty("today").GetString()!, CultureInfo.InvariantCulture);
        var items = calendar.GetProperty("items").EnumerateArray().ToList();
        items.ShouldNotBeEmpty();
        items.ShouldContain(i => i.GetProperty("name").GetString() == "IVA (bimestral)");
        items.Select(i => i.GetProperty("daysLeft").GetInt32()).ShouldBe(items.Select(i => Due(i).DayNumber - today.DayNumber));
        items.Select(Due).ShouldBeInOrder();
        (await CodeAsync(company, $"{Route(company)}/fiscal-calendar?from=2027-01-02&to=2027-01-01")).ShouldBe("localization.report.period_invalid");
        (await CodeAsync(company, $"{Route(company)}/fiscal-calendar?from=2026-01-01&to=2027-12-31")).ShouldBe("localization.report.period_too_long");

        static DateOnly Due(JsonElement item) => DateOnly.Parse(item.GetProperty("dueDate").GetString()!, CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task Without_permission_or_from_another_tenant_there_is_no_report_nor_calendar()
    {
        var company = await api.CompanyAsync("co");
        using var stranger = await ConformanceCompany.CreateAsync(api, "co");
        using var member = api.Api.ClientFor(await IdentityTestData.CreateUserAsync(api.Database.AppServices, company.Stock.TenantId));
        using var anonymous = api.Api.CreateClient();
        string[] routes = ["fiscal-calendar", "legal-reports?year=2026", "legal-reports/co.exogenous/file?year=2026&format=example_payments"];
        foreach (var path in routes.Select(r => $"{Route(company)}/{r}"))
        {
            await AccessTestData.ShouldFailAsync(await member.GetAsync(path, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
            (await anonymous.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using var foreign = await stranger.Client.GetAsync(path, Ct);
            foreign.StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
            (await foreign.Content.ReadAsStringAsync(Ct)).ShouldNotContain("Tercero co");
        }
    }

    [Fact]
    public async Task The_printed_document_has_the_fields_of_the_country_and_a_note_names_its_invoice()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "co");
        var flows = new DocumentFlows(company);
        var invoice = await flows.IssueAsync("sales.invoice");
        var note = await flows.CreditAsync(invoice);
        var support = await flows.IssueAsync("purchasing.support_document");

        var printed = await HtmlAsync(company, invoice);
        printed.ShouldContain("Factura electrónica de venta");
        printed.ShouldContain("Responsable de IVA", Case.Sensitive, "El valor de una lista sale con su nombre, no con su código.");
        printed.ShouldContain("Numeración autorizada");
        printed.ShouldContain("Leyenda de ejemplo de la factura");
        printed.ShouldNotContain("localization.print.", Case.Sensitive, "No queda ninguna clave sin traducir.");
        (await HtmlAsync(company, invoice, "en-US")).ShouldContain("Electronic sales invoice");

        var printedNote = await HtmlAsync(company, note);
        printedNote.ShouldContain("Nota crédito electrónica");
        printedNote.ShouldContain(invoice.Body.GetProperty("header").GetProperty("number").GetString()!);
        (await HtmlAsync(company, support)).ShouldContain("Documento soporte");
    }

    [Fact]
    public async Task Documents_are_kept_until_the_end_of_the_year_and_what_the_country_does_not_define_is_never_archived()
    {
        var company = await api.CompanyAsync("co");
        await company.InScopeAsync(async (services, ct) =>
        {
            var retention = services.GetRequiredService<IDocumentRetention>();
            var years = company.Package.Data.DocumentRetentions.First(r => r.DocumentType == "sales.invoice").Years;
            (await retention.FindAsync(company.Company, "sales.invoice", new DateOnly(2026, 1, 1), ct))
                .ShouldBe(new DocumentRetentionPeriod(years, new DateOnly(2026 + years, 12, 31)));
            (await retention.FindAsync(company.Company, "sales.unknown", new DateOnly(2026, 1, 1), ct)).ShouldBeNull();
            (await retention.FindAsync(Guid.NewGuid(), "sales.invoice", new DateOnly(2026, 1, 1), ct)).ShouldBeNull();
            return true;
        });
    }

    [Fact]
    public async Task Each_deadline_is_announced_once_per_notice_even_with_two_workers()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "co");
        // Dos días antes de un vencimiento, a una hora en que en Colombia todavía es el día anterior al de UTC.
        var clock = new FixedClock(new DateTimeOffset(2027, 1, 10, 2, 0, 0, TimeSpan.Zero));
        await using var first = Worker(clock);
        await using var second = Worker(clock);

        await Task.WhenAll(
            first.Services.GetRequiredService<FiscalCalendarAlerts>().RunAsync(Ct), second.Services.GetRequiredService<FiscalCalendarAlerts>().RunAsync(Ct));
        await first.Services.GetRequiredService<FiscalCalendarAlerts>().RunAsync(Ct);

        var events = first.Published.Events.Concat(second.Published.Events).OfType<FiscalDeadlineApproaching>()
            .Where(e => e.CompanyId == company.Company).ToList();
        events.ShouldNotBeEmpty();
        events.ShouldBeUnique();
        events.ShouldAllBe(e => e.DaysLeft == e.DueDate.DayNumber - new DateOnly(2027, 1, 9).DayNumber, "Los días se cuentan con la fecha de Colombia.");
        (await company.Stock.ScalarAsync<long>("SELECT count(*) FROM localization.fiscal_deadline_alert")).ShouldBe(events.Count);

        // El día del vencimiento toca otro aviso.
        var due = events.MinBy(e => e.DueDate)!;
        clock.Now = new DateTimeOffset(due.DueDate, new TimeOnly(15, 0), TimeSpan.Zero);
        await first.Services.GetRequiredService<FiscalCalendarAlerts>().RunAsync(Ct);
        first.Published.Events.OfType<FiscalDeadlineApproaching>()
            .ShouldContain(e => e.CompanyId == company.Company && e.Obligation == due.Obligation && e.DueDate == due.DueDate && e.DaysLeft == 0);
    }

    /// <summary>Como en el worker: sin petición, lo hace el usuario del sistema.</summary>
    private IdentityApiFactory Worker(TimeProvider clock) => new(api.Database, configure: services =>
    {
        services.AddSingleton(clock);
        services.Replace(ServiceDescriptor.Scoped<ICurrentUser>(s => s.GetRequiredService<ActingUser>()));
    });

    private static string Route(ConformanceCompany company) => $"/api/v1/localization/companies/{company.Company}";

    /// <summary>Cambia la fecha de un emitido, que es inmutable, saltándose sus disparadores: solo se puede como dueño de la base.</summary>
    private Task MoveAsync(string schema, Guid id, string date) => PostgresFixture.ExecuteAsync(
        api.Database.OwnerConnectionString,
        $"SET session_replication_role = replica; UPDATE {schema}.document SET document_date = '{date}' WHERE id = '{id}'; RESET session_replication_role");

    private static async Task<string> CodeAsync(ConformanceCompany company, string route)
    {
        using var response = await company.Client.GetAsync(route, Ct);
        response.IsSuccessStatusCode.ShouldBeFalse();
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!;
    }

    private static async Task<List<string[]>> DownloadAsync(ConformanceCompany company, string request)
    {
        using var response = await company.Client.GetAsync($"{Route(company)}/legal-reports/{request}", Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/csv");
        var delimiter = request.StartsWith("co.exogenous", StringComparison.Ordinal) ? ';' : ',';
        return [.. text.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split(delimiter))];
    }

    private static decimal Sum(List<string[]> rows, string column)
    {
        var index = Array.IndexOf(rows[0], column);
        return rows.Skip(1).Sum(r => decimal.Parse(r[index], CultureInfo.InvariantCulture));
    }

    private static Task<string> HtmlAsync(ConformanceCompany company, IssuedDocument issued, string language = "es-CO") =>
        DocumentFlows.WithDocumentAsync(company, issued.Type, issued.Id, async (services, _, document, ct) =>
            WebUtility.HtmlDecode(await services.GetRequiredService<DocumentHtmlRenderer>().RenderAsync(document, language, 2, ct)));

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
