using System.Globalization;
using System.Text;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Rates;
using Erp.Localization.CO;
using Erp.Localization.CO.Fiscal;
using Erp.Localization.CO.Rates;

namespace Erp.UnitTests.Localization.CO;

/// <summary>Tasa oficial, calendario y reportes legales de Colombia. Las fechas, plazos y formatos del paquete son de ejemplo.</summary>
public sealed class ColombiaComplianceTests
{
    private static readonly LocalizationPackage Package = LocalizationPackage.Load(typeof(ColombiaModule).Assembly);
    private static readonly LocalizationRegistry Registry = new([Package], []);
    private static readonly DateOnly Friday = new(2026, 12, 25);

    [Fact]
    public void The_rate_of_a_weekend_is_kept_for_each_of_its_days_and_only_for_the_days_asked()
    {
        var rates = Rates("""
            [{"valor":"3386.6","unidad":"COP","vigenciadesde":"2026-12-25T00:00:00.000","vigenciahasta":"2026-12-28T00:00:00.000"},
             {"valor":"3390.15","unidad":"COP","vigenciadesde":"2026-12-29T00:00:00.000","vigenciahasta":"2026-12-29T00:00:00.000"}]
            """, Friday.AddDays(1), Friday.AddDays(4));

        rates.ShouldBe(
        [
            new ProvidedRate("USD", "COP", Friday.AddDays(1), TimeOnly.MinValue, 3386.6m),
            new ProvidedRate("USD", "COP", Friday.AddDays(2), TimeOnly.MinValue, 3386.6m),
            new ProvidedRate("USD", "COP", Friday.AddDays(3), TimeOnly.MinValue, 3386.6m),
            new ProvidedRate("USD", "COP", Friday.AddDays(4), TimeOnly.MinValue, 3390.15m),
        ]);
    }

    [Theory]
    [InlineData("""[{"valor":"3386.6","unidad":"EUR","vigenciadesde":"2026-12-25T00:00:00.000","vigenciahasta":"2026-12-25T00:00:00.000"}]""")]
    [InlineData("""[{"unidad":"COP","vigenciadesde":"2026-12-25T00:00:00.000","vigenciahasta":"2026-12-25T00:00:00.000"}]""")]
    [InlineData("""[{"valor":"3.386,60","unidad":"COP","vigenciadesde":"2026-12-25T00:00:00.000","vigenciahasta":"2026-12-25T00:00:00.000"}]""")]
    [InlineData("""{"error":true}""")]
    [InlineData("""
        [{"valor":"1","unidad":"COP","vigenciadesde":"2026-12-25T00:00:00.000","vigenciahasta":"2026-12-26T00:00:00.000"},
         {"valor":"2","unidad":"COP","vigenciadesde":"2026-12-26T00:00:00.000","vigenciahasta":"2026-12-26T00:00:00.000"}]
        """)]
    public void An_answer_that_is_not_understood_gives_no_rate_at_all(string answer) =>
        Should.Throw<FormatException>(() => Rates(answer, Friday, Friday.AddDays(3)));

    [Fact]
    public void Each_company_gets_the_date_of_the_last_digit_of_its_identification()
    {
        DueDate("900100201").ShouldBe(new DateOnly(2027, 1, 11));
        DueDate("900100205").ShouldBe(new DateOnly(2027, 1, 15));
        DueDate("900100200").ShouldBe(new DateOnly(2027, 1, 20));
        DueDate(null).ShouldBe(new DateOnly(2027, 1, 11), "Sin identificación, la primera de todas.");

        static DateOnly DueDate(string? taxId) => new SeededFiscalCalendar(Registry)
            .GetDeadlines(Company(taxId: taxId), new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31))
            .Single(d => d.Code == "co.withholding").DueDate;
    }

    [Fact]
    public void A_company_that_does_not_withhold_has_no_withholding_deadlines()
    {
        var (from, to) = (new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31));
        var calendar = new SeededFiscalCalendar(Registry);

        calendar.GetDeadlines(Company(agent: "yes"), from, to).ShouldContain(d => d.Code == "co.withholding");
        calendar.GetDeadlines(Company(agent: "no"), from, to).ShouldNotContain(d => d.Code == "co.withholding");
        calendar.GetDeadlines(Company() with { Package = null }, from, to).ShouldBeEmpty();
    }

    [Fact]
    public void A_year_of_third_party_information_is_exported_by_party_and_concept()
    {
        var supplier = Party("900300400", "Proveedor; \"Uno\"");
        var other = Party("900300500", "=Otro");
        FiscalDocument[] year =
        [
            Purchase("purchasing.invoice", "FC-1", new DateOnly(2026, 1, 1), supplier, 1000.40m),
            Purchase("purchasing.support_document", "DS-1", new DateOnly(2026, 6, 15), supplier, 500.20m),
            Purchase("purchasing.credit_note", "NC-1", new DateOnly(2026, 12, 31), supplier, 100m),
            // En dólares: se informa en pesos con la tasa del documento.
            Purchase("purchasing.invoice", "FC-2", new DateOnly(2026, 7, 1), other, 10m) with { Currency = "USD", ExchangeRate = 4000.5m },
            // Nada de esto cuenta: anulada, de otro año y de venta.
            Purchase("purchasing.invoice", "FC-3", new DateOnly(2026, 7, 2), supplier, 99999m) with { IsVoided = true },
            Purchase("purchasing.invoice", "FC-4", new DateOnly(2025, 12, 31), supplier, 99999m),
            Purchase("sales.invoice", "FV-1", new DateOnly(2026, 7, 2), supplier, 99999m),
        ];

        var file = Exogenous("example_payments", 2026, year);

        file.IsSuccess.ShouldBeTrue();
        file.Value.FileName.ShouldBe("co.exogenous-example_payments-2026.csv");
        Lines(file.Value).ShouldBe(
        [
            "Concepto;Tipo de documento;Número de identificación;DV;Nombre o razón social;Municipio;Pago o abono en cuenta;IVA;Retención en la fuente;Retención de IVA",
            $"EJEMPLO-1;{LegalIdType};900300400;1;\"Proveedor; \"\"Uno\"\"\";11001;1401;266;35;0",
            $"EJEMPLO-1;{LegalIdType};900300500;1;'=Otro;11001;40005;7601;1000;0",
        ]);
    }

    [Fact]
    public void A_year_without_its_own_formats_is_not_exported_with_those_of_another()
    {
        new ExogenousReport(Registry).GetFormats(Company(), 2026).ShouldNotBeEmpty();
        new ExogenousReport(Registry).GetFormats(Company(), 2027).ShouldBeEmpty();

        Exogenous("example_payments", 2027).Error.Code.ShouldBe("localization.report.format_not_found");
        Exogenous(null, 2026).Error.Code.ShouldBe("localization.report.format_required");
    }

    [Fact]
    public void The_withholdings_of_a_period_are_grouped_by_rate_and_the_credit_note_subtracts()
    {
        var supplier = Party("900300400", "Proveedor");
        FiscalDocument[] month =
        [
            Purchase("purchasing.invoice", "FC-1", new DateOnly(2026, 3, 1), supplier, 1000m),
            Purchase("purchasing.invoice", "FC-2", new DateOnly(2026, 3, 31), supplier, 200m),
            Purchase("purchasing.credit_note", "NC-1", new DateOnly(2026, 3, 31), supplier, 100m),
            Purchase("purchasing.invoice", "FC-3", new DateOnly(2026, 4, 1), supplier, 5000m),
        ];

        var file = new WithholdingsReport(Registry).Generate(
            new LegalReportInput(Company(), new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), month, [], "summary"));

        var rows = Lines(file.Value);
        rows.Length.ShouldBe(2, "Una sola retención y tarifa.");
        rows[1].ShouldContain("Retefuente");
        rows[1].ShouldEndWith("3,1100.00,27.50");
    }

    [Fact]
    public void Every_document_the_engine_issues_with_fiscal_value_has_a_retention_period()
    {
        var kept = Package.Data.DocumentRetentions.Select(r => r.DocumentType).ToList();

        kept.ShouldBeUnique();
        kept.ShouldContain("sales.invoice");
        kept.ShouldContain("purchasing.support_document");
        Package.Data.DocumentRetentions.ShouldAllBe(r => r.Years > 0);
    }

    [Theory]
    [InlineData("sales.invoice")]
    [InlineData("sales.credit_note")]
    [InlineData("sales.debit_note")]
    [InlineData("purchasing.support_document")]
    public void Each_fiscal_document_has_its_own_template_with_its_parts_included(string type)
    {
        var template = Package.Data.Templates.Single(t => t.DocumentType == type).Content;

        template.ShouldNotContain("{% include");
        template.ShouldContain("fields.footer");
        template.ShouldContain("fiscal.unique_code");
    }

    private static string LegalIdType => Package.Data.IdTypes.Single(t => t.Code == "co_nit").LegalCode;

    private static IReadOnlyList<ProvidedRate> Rates(string answer, DateOnly from, DateOnly to) =>
        OpenDataRateProvider.Parse(Encoding.UTF8.GetBytes(answer), from, to, new OpenDataRateOptions());

    private static Erp.SharedKernel.Results.Result<LegalReportFile> Exogenous(string? format, int year, params FiscalDocument[] documents) =>
        new ExogenousReport(Registry).Generate(
            new LegalReportInput(Company(), new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), documents, [], format));

    /// <summary>Sin la marca de UTF-8, que solo le sirve a la hoja de cálculo.</summary>
    private static string[] Lines(LegalReportFile file) =>
        Encoding.UTF8.GetString(file.Content.Span).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    private static CompanyProfile Company(string? taxId = "900100201", string agent = "yes") => new(
        Guid.CreateVersion7(), "Empresa", "CO", "COP",
        new CompanyFiscalData("co_nit", taxId, null, $$"""{ "co.withholding_agent": "{{agent}}", "co.vat_regime": "responsible", "co.income_regime": "filer" }"""),
        new ActivePackage("co", Package.Manifest.Version));

    private static FiscalParty Party(string number, string name) => new(
        Guid.CreateVersion7(), name, "co_nit", number, "1", new[] { ("co.municipality", "11001") }.ToLookup(a => a.Item1, a => a.Item2));

    /// <summary>Con IVA del 19 % y retención en la fuente del 2,5 %.</summary>
    private static FiscalDocument Purchase(string type, string number, DateOnly date, FiscalParty party, decimal net)
    {
        FiscalTax[] taxes = [new("iva", 19m, net, net * 0.19m, false), new("retefuente", 2.5m, net, net * 0.025m, true)];
        return new FiscalDocument(
            Guid.CreateVersion7(), Company(), type, null, number, date, new DateTimeOffset(date, TimeOnly.MinValue, TimeSpan.Zero), "none", false, party,
            "COP", 1m, [new FiscalLine(1, "Producto", 1m, "unit", net, 0m, net, net * 1.19m, "co.general", "co.goods", taxes)], taxes,
            net, net * 0.19m, net * 0.025m, 0m, net * 1.19m, net * 1.165m, [], "{}");
    }
}
