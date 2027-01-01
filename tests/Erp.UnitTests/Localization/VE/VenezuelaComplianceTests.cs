using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.VE;
using Erp.Localization.VE.Fiscal;
using Erp.SharedKernel.Results;

namespace Erp.UnitTests.Localization.VE;

/// <summary>Libros, archivos para el portal, calendario y conservación de Venezuela, sin validar por un contador.</summary>
public sealed class VenezuelaComplianceTests
{
    private static readonly LocalizationPackage Package = LocalizationPackage.Load(typeof(VenezuelaModule).Assembly);
    private static readonly LocalizationRegistry Registry = new([Package], []);
    private static readonly DateOnly Day = new(2027, 2, 10);
    private static readonly FiscalParty Supplier = Party("J87654321", "3", "Proveedor, C.A.", "legal_domiciled");
    private static readonly FiscalParty Consumer = new(Guid.CreateVersion7(), "Ana", "ve_ci", "V12345678", null, Attributes(null));

    private static readonly string[] Fiscal =
    [
        "sales.invoice", "sales.pos_ticket", "sales.credit_note", "sales.debit_note", "purchasing.invoice", "purchasing.credit_note",
        "purchasing.withholding_certificate",
    ];

    /// <summary>Las líneas del archivo de IVA, con <c>|</c> donde van los tabuladores. Lo retenido que sobra al repartir queda en la última alícuota.</summary>
    private static readonly string[] VatLines =
    [
        "J123456784|202702|2027-02-08|C|01|J876543213|F-0009|00-123|324.00|300.00|18.00|0|20270200000001|0.00|8.00|0",
        "J123456784|202702|2027-02-08|C|01|J876543213|F-0009|00-123|1410.00|1000.00|120.01|0|20270200000001|250.00|16.00|0",
        "J123456784|202702|2027-02-09|C|03|J876543213|NC-5|0|116.00|100.00|12.00|F-0009|20270200000002|0.00|16.00|0",
    ];

    // --- Calendario ---

    [Theory]
    [InlineData("0", "2027-01-08", "2027-01-25")]
    [InlineData("3", "2027-01-13", "2027-01-20")]
    [InlineData("4", "2027-01-15", "2027-01-28")]
    [InlineData("5", "2027-01-04", "2027-01-19")]
    [InlineData("7", "2027-01-05", "2027-01-26")]
    [InlineData("9", "2027-01-14", "2027-01-29")]
    public void A_special_company_is_due_by_its_check_digit_and_not_by_the_last_of_the_number(string checkDigit, string december, string january)
    {
        var due = Deadlines(Company("special", checkDigit: checkDigit)).Where(d => d.Code == "ve.vat_withholding" && d.DueDate.Month == 1).ToList();

        due.Select(d => (d.PeriodStart, d.PeriodEnd, d.DueDate)).ShouldBe(
        [
            (new DateOnly(2026, 12, 16), new DateOnly(2026, 12, 31), Date(december)),
            (new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 15), Date(january)),
        ]);
    }

    [Fact]
    public void Without_the_check_digit_the_earliest_date_is_announced() =>
        Deadlines(Company("special", checkDigit: null)).First(d => d.Code == "ve.special_fortnight").DueDate.ShouldBe(new DateOnly(2027, 1, 4));

    [Fact]
    public void Each_company_only_sees_its_own_obligations()
    {
        Count(Company("special")).ShouldBe(
            [("ve.income_annual", 1), ("ve.income_withholding", 12), ("ve.special_fortnight", 24), ("ve.vat_withholding", 24)]);
        Count(Company("regular")).ShouldBe([("ve.income_annual", 1), ("ve.income_withholding", 12), ("ve.vat_monthly", 12)]);
        Count(Company("regular", agent: "no", regime: "formal")).ShouldBe([("ve.income_annual", 1)]);

        static List<(string, int)> Count(CompanyProfile company) =>
            [.. Deadlines(company).GroupBy(d => d.Code).Select(g => (g.Key, g.Count())).OrderBy(g => g.Key, StringComparer.Ordinal)];
    }

    [Fact]
    public void Each_half_month_is_due_in_its_part_of_the_month()
    {
        foreach (var deadline in Package.Data.FiscalDeadlines.Where(d => d.Obligation is "ve.special_fortnight" or "ve.vat_withholding"))
        {
            var firstHalf = deadline.PeriodStart.Day == 1;
            deadline.DueDates.Count.ShouldBe(10);
            deadline.DueDates.Values.ShouldAllBe(d => firstHalf ? d.Day > 15 && d.Month == deadline.PeriodEnd.Month : d.Day <= 15, deadline.Key);
            deadline.DueDates.Values.ShouldAllBe(d => d > deadline.PeriodEnd && d.DayOfWeek != DayOfWeek.Saturday && d.DayOfWeek != DayOfWeek.Sunday, deadline.Key);
        }
    }

    [Fact]
    public void Every_document_with_fiscal_value_has_a_retention_period()
    {
        var kept = Package.Data.DocumentRetentions.Select(r => r.DocumentType).ToList();

        kept.ShouldBeUnique();
        Fiscal.Except(kept).ShouldBeEmpty();
    }

    // --- Retenciones de IVA ---

    [Fact]
    public void The_vat_file_has_a_line_of_16_columns_for_each_document_and_rate()
    {
        var file = VatFile(
            Certificate("20270200000002", CreditNoteLine()),
            Certificate("20270200000001", Line("F-0009", 1_550m, 138.01m, new("iva", 8m, 300m, 24m, false), new("iva", 16m, 1_000m, 160m, false)))).Value;

        (file.FileName, file.ContentType).ShouldBe(("ve.vat_withholdings-20270201-20270215.txt", "text/plain"));
        Encoding.ASCII.GetString(file.Content.Span).ShouldBe(string.Concat(VatLines.Select(l => l.Replace('|', '\t') + "\r\n")));
    }

    [Fact]
    public void A_luxury_good_is_reported_with_the_sum_of_both_rates()
    {
        var file = VatFile(Certificate("20270200000001", Line("F-1", 1_500m, 292.5m, new("iva", 16m, 1_500m, 240m, false), new("iva_adicional", 15m, 1_000m, 150m, false))));

        Cells(file).Select(c => (c[8], c[9], c[10], c[14])).ShouldBe(
            [("580.00", "500.00", "60.00", "16.00"), ("1310.00", "1000.00", "232.50", "31.00")], "80 de 390 son de la general y 310 de la sumada.");
    }

    [Fact]
    public void A_supplier_without_rif_goes_with_a_zero_and_long_numbers_keep_their_end()
    {
        var line = Line("ABC 1234567890-1234567890", 100m, 16m, new FiscalTax("iva", 16m, 100m, 16m, false));
        var cells = Cells(VatFile(Certificate("20270200000001", line) with { Party = Consumer })).ShouldHaveSingleItem();

        (cells[5], cells[6]).ShouldBe(("0", "234567890-1234567890"));
    }

    [Theory]
    [InlineData("RET-1", "purchasing.invoice", "localization.report.value_unmapped")]
    [InlineData("20270200000001", "purchasing.support_document", "localization.report.value_unmapped")]
    [InlineData("20270200000001", "purchasing.credit_note", "localization.report.value_unmapped")]
    public void A_certificate_the_portal_would_reject_stops_the_file(string number, string type, string error) =>
        VatFile(Certificate(number, Line("F-1", 100m, 12m, new FiscalTax("iva", 16m, 100m, 16m, false)) with { DocumentType = type })).Error.Code.ShouldBe(error);

    [Theory]
    [InlineData("2027-02-10", "2027-02-20", "period_mismatch")]
    [InlineData("2027-01-16", "2027-02-20", "period_mismatch")]
    [InlineData("2027-02-16", "2027-02-28", "empty")]
    public void The_vat_file_is_of_one_half_month(string from, string to, string error) =>
        new VatWithholdingFile(Registry).Generate(Input(Date(from), Date(to)) with
        {
            Certificates = [Certificate("20270200000001", Line("F-1", 100m, 12m, new FiscalTax("iva", 16m, 100m, 16m, false)))],
        }).Error.Code.ShouldBe("localization.report." + error);

    [Fact]
    public void Without_the_full_rif_of_the_company_there_is_no_file()
    {
        var input = Input(new(2027, 2, 1), new(2027, 2, 15)) with { Company = Company("special", checkDigit: null) };

        new VatWithholdingFile(Registry).Generate(input).Error.ShouldBe(LegalReportErrors.CompanyIdRequired);
        new IncomeWithholdingFile().Generate(input).Error.ShouldBe(LegalReportErrors.CompanyIdRequired);
    }

    // --- Retenciones de ISLR ---

    [Fact]
    public void The_income_file_lists_each_payment_also_those_without_withholding()
    {
        var person = Party("V12345678", "1", "Ana", "natural_resident");
        var invoice = Purchase("F-1", Day, 1_000m, 2m, "ve.services") with { External = new("FAC 0000-123456789", "00-00000101", Day.AddDays(-3)) };
        var small = Purchase("DS-1", Day.AddDays(1), 500m, null, "ve.fees", "purchasing.support_document") with { Party = person, ExchangeRate = 2m };
        var goods = Purchase("F-2", Day, 99m, null, null);

        var file = IncomeFile(small, invoice, goods).Value;

        (file.FileName, file.ContentType).ShouldBe(("ve.income_withholdings-20270201-20270228.xml", "application/xml"));
        var root = XDocument.Parse(Encoding.UTF8.GetString(file.Content.Span)).Root!;
        (root.Name.LocalName, root.Attribute("RifAgente")!.Value, root.Attribute("Periodo")!.Value).ShouldBe(("RelacionRetencionesISLR", "J123456784", "202702"));
        root.Elements("DetalleRetencion").Select(d => string.Join('|', d.Elements().Select(e => $"{e.Name.LocalName}={e.Value}"))).ShouldBe(
        [
            "RifRetenido=J876543213|NumeroFactura=0123456789|NumeroControl=0000000101|FechaOperacion=10/02/2027|CodigoConcepto=055|MontoOperacion=1000.00|PorcentajeRetencion=2.00",
            "RifRetenido=V123456781|NumeroFactura=0|NumeroControl=NA|FechaOperacion=11/02/2027|CodigoConcepto=002|MontoOperacion=1000.00|PorcentajeRetencion=0.00",
        ]);
    }

    [Fact]
    public void A_credit_note_lowers_the_payment_of_its_month_and_a_full_one_removes_it()
    {
        var (partial, full) = (Purchase("F-1", Day, 1_000m, 2m, "ve.services"), Purchase("F-2", Day, 300m, 2m, "ve.services"));
        var old = Purchase("F-0", Day.AddMonths(-1), 700m, 2m, "ve.services");

        var file = IncomeFile(partial, full, Credit(partial, 250m), Credit(full, 300m), Credit(old, 700m));

        XDocument.Parse(Encoding.UTF8.GetString(file.Value.Content.Span)).Descendants("MontoOperacion").Select(m => m.Value).ShouldBe(["750.00"]);

        static FiscalDocument Credit(FiscalDocument invoice, decimal net) =>
            Purchase("NC", Day, net, 2m, "ve.services", "purchasing.credit_note") with { References = [new(invoice.Id, invoice.DocumentType, invoice.Number, invoice.Date)] };
    }

    [Fact]
    public void A_payment_without_official_code_stops_the_income_file()
    {
        var foreign = Purchase("F-9", Day, 100m, null, "ve.fees") with { Party = Party("J87654321", "3", "Extranjera", "legal_non_domiciled") };

        var error = IncomeFile(foreign).Error;

        error.Code.ShouldBe("localization.report.value_unmapped");
        IncomeFile(Purchase("F-9", Day, 100m, null, "ve.fees") with { Party = Consumer }).Error.Code.ShouldBe("localization.report.value_unmapped", "Sin RIF.");
        IncomeFile(Purchase("F-9", Day, 100m, null, null)).Error.ShouldBe(LegalReportErrors.Empty);
        new IncomeWithholdingFile().Generate(Input(new(2027, 1, 31), new(2027, 2, 28))).Error.ShouldBe(LegalReportErrors.PeriodMismatch);
    }

    // --- Libros ---

    [Fact]
    public void The_purchase_book_shows_what_the_supplier_document_says_and_a_late_certificate_on_its_own()
    {
        var invoice = Purchase("C-1", Day, 1_000m, null, null) with { External = new("F-77", "00-77", Day.AddDays(-5)) };
        var note = Purchase("C-2", Day, 100m, null, null, "purchasing.credit_note") with
        {
            External = new("NC-7", null, null), References = [new(invoice.Id, invoice.DocumentType, "C-1", Day) { External = invoice.External }],
        };
        var voided = Purchase("C-3", Day, 50m, null, null) with { IsVoided = true };
        FiscalTax vat = new("iva", 16m, 1_000m, 160m, false);
        var certificates = new[]
        {
            Certificate("20270200000001", Line("F-77", 1_000m, 120m, vat) with { DocumentId = invoice.Id }),
            Certificate("20270200000002", Line("F-10", 1_000m, 99m, vat)),
            Certificate("20270200000003", Line("F-77", 1_000m, 20m, vat) with { DocumentId = invoice.Id }) with { TaxCode = "ret_islr" },
            Certificate("X", Line("F-77", 1_000m, 1m, vat)) with { Side = FiscalCertificateSide.Received },
        };

        var rows = Book(new PurchaseBook(), "detail", [note, invoice, voided], certificates);

        rows.ShouldBe(
        [
            "N.º;Fecha;Tipo;N.º de documento;Hasta el N.º;N.º de control;Documento afectado;Proveedor;RIF o identificación;Total con IVA;Compras exentas o no sujetas;Base 16 %;IVA 16 %;IVA retenido;N.º de comprobante",
            "1;10/02/2027;Nota de crédito;NC-7;;;F-77;Proveedor, C.A.;J876543213;-116,00;0,00;-100,00;-16,00;0,00;",
            "2;05/02/2027;Factura;F-77;;00-77;;Proveedor, C.A.;J876543213;1160,00;0,00;1000,00;160,00;120,00;20270200000001",
            "3;10/02/2027;Comprobante de retención;;;;F-10;Proveedor, C.A.;J876543213;0,00;0,00;0,00;0,00;99,00;20270200000002",
        ]);
        Book(new PurchaseBook(), "summary", [note, invoice, voided], certificates).ShouldBe(
            ["Concepto;Base;IVA", "Compras exentas o no sujetas;0,00;0,00", "Base 16 %;900,00;144,00", "Total;900,00;144,00", "IVA retenido;;219,00"]);
    }

    [Fact]
    public void The_sales_book_summarizes_consecutive_sales_to_consumers_and_keeps_voided_numbers()
    {
        var rows = Book(
            new SalesBook(), "detail",
            [
                Sale("F-11", Supplier), Sale("F-10", Consumer), Sale("F-9", Consumer), Sale("F-12", Consumer) with { IsVoided = true }, Sale("F-13", null),
                Sale("F-15", Consumer), Sale("F-16", Consumer, Day.AddDays(1)),
            ], []);

        rows.Skip(1).Select(r => r.Split(';')).Select(c => (c[2], c[3], c[4], c[7], c[9])).ShouldBe(
        [
            ("Resumen: Factura", "F-9", "F-10", "Ventas a no contribuyentes", "232,00"),
            ("Factura", "F-11", "", "Proveedor, C.A.", "116,00"),
            ("Factura (anulada)", "F-12", "", "Ana", "0,00"),
            ("Resumen: Factura", "F-13", "F-13", "Ventas a no contribuyentes", "116,00"),
            ("Resumen: Factura", "F-15", "F-15", "Ventas a no contribuyentes", "116,00"),
            ("Resumen: Factura", "F-16", "F-16", "Ventas a no contribuyentes", "116,00"),
        ]);
    }

    [Fact]
    public void What_a_customer_withheld_goes_with_its_invoice_in_the_sales_book()
    {
        var invoice = Sale("F-1", Supplier);
        var certificate = Certificate("20270200000045", Line("F-1", 100m, 12m) with { DocumentId = invoice.Id, Net = null }) with { Side = FiscalCertificateSide.Received };

        var row = Book(new SalesBook(), "detail", [invoice], [certificate])[1].Split(';');

        row[^2..].ShouldBe(["12,00", "20270200000045"]);
    }

    /// <summary>Con cada tasa se redondean por separado la base, el impuesto y lo exento: el renglón tiene que cuadrar igual.</summary>
    [Theory]
    [InlineData("36.5713")]
    [InlineData("900.5")]
    [InlineData("0.3333333333")]
    public void A_foreign_document_squares_in_bolivars(string rate)
    {
        var factor = decimal.Parse(rate, CultureInfo.InvariantCulture);
        FiscalTax[] taxes = [new("iva", 8m, 33.33m, 2.67m, false), new("iva", 16m, 77.77m, 12.44m, false), new("iva_adicional", 15m, 11.11m, 1.67m, false)];

        var figures = VatFigures.Of(taxes, 150m, factor);

        figures.Rows.Select(r => r.Rate).ShouldBe([8m, 16m, 31m]);
        (figures.Exempt + figures.Rows.Sum(r => r.Base)).ShouldBe(VatFigures.Round(150m * factor));
        figures.Amount.ShouldBe(taxes.Sum(t => VatFigures.Round(t.Amount * factor)));
        figures.Total.ShouldBe((150m + 16.78m) * factor, 0.03m);
    }

    [Fact]
    public void A_book_asks_which_format()
    {
        var input = Input(new(2027, 2, 1), new(2027, 2, 28));

        new SalesBook().Generate(input).Error.ShouldBe(LegalReportErrors.FormatRequired);
        new SalesBook().Generate(input with { Format = "other" }).Error.Code.ShouldBe("localization.report.format_not_found");
        Book(new SalesBook(), "detail", [], []).ShouldHaveSingleItem("Sin ventas, solo los títulos.");
    }

    // --- Datos ---

    private static DateOnly Date(string text) => DateOnly.Parse(text, CultureInfo.InvariantCulture);

    private static IReadOnlyList<FiscalDeadline> Deadlines(CompanyProfile company) =>
        new SeededFiscalCalendar(Registry).GetDeadlines(company, new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31));

    private static LegalReportInput Input(DateOnly from, DateOnly to) => new(Company("special"), from, to, [], []);

    private static Result<LegalReportFile> VatFile(params FiscalCertificate[] certificates) =>
        new VatWithholdingFile(Registry).Generate(Input(new(2027, 2, 1), new(2027, 2, 15)) with { Certificates = certificates });

    private static Result<LegalReportFile> IncomeFile(params FiscalDocument[] documents) =>
        new IncomeWithholdingFile().Generate(Input(new(2027, 2, 1), new(2027, 2, 28)) with { Documents = documents });

    private static string[] Book(ILegalReport book, string format, FiscalDocument[] documents, FiscalCertificate[] certificates)
    {
        var file = book.Generate(Input(new(2027, 2, 1), new(2027, 2, 28)) with { Documents = documents, Certificates = certificates, Format = format });
        return Encoding.UTF8.GetString(file.Value.Content.Span).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
    }

    private static List<string[]> Cells(Result<LegalReportFile> file) =>
        [.. Encoding.ASCII.GetString(file.Value.Content.Span).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t'))];

    private static CompanyProfile Company(string taxpayer, string? checkDigit = "4", string agent = "yes", string regime = "ordinary") => new(
        Guid.CreateVersion7(), "Empresa", "VE", "VES",
        new CompanyFiscalData(
            "ve_rif", "J12345678", checkDigit,
            $$"""{ "ve.taxpayer_class": "{{taxpayer}}", "ve.withholding_agent": "{{agent}}", "ve.vat_regime": "{{regime}}" }"""),
        new ActivePackage("ve", Package.Manifest.Version));

    private static FiscalParty Party(string number, string checkDigit, string name, string person) =>
        new(Guid.CreateVersion7(), name, "ve_rif", number, checkDigit, Attributes(person));

    private static ILookup<string, string> Attributes(string? person) =>
        new[] { ("ve.income_person", person) }.Where(a => a.Item2 is not null).ToLookup(a => a.Item1, a => a.Item2!);

    private static FiscalCertificate Certificate(string number, params FiscalCertificateLine[] lines) =>
        new(Guid.CreateVersion7(), FiscalCertificateSide.Issued, "ret_iva", number, Day, Supplier.Id, lines) { Party = Supplier };

    private static FiscalCertificateLine Line(string number, decimal net, decimal withheld, params FiscalTax[] taxes) =>
        new(Guid.CreateVersion7(), "purchasing.invoice", number, "00-123", new DateOnly(2027, 2, 8), net, taxes.Sum(t => t.Amount), 75m, withheld, taxes, null);

    private static FiscalCertificateLine CreditNoteLine() => new(
        Guid.CreateVersion7(), "purchasing.credit_note", "NC-5", null, new DateOnly(2027, 2, 9), -100m, -16m, 75m, -12m, [new("iva", 16m, -100m, -16m, false)],
        new FiscalReference(Guid.CreateVersion7(), "purchasing.invoice", "C-1", Day) { External = new("F-0009", null, null) });

    private static FiscalDocument Sale(string number, FiscalParty? party, DateOnly? date = null) =>
        Document("sales.invoice", number, date ?? Day, 100m, party, [new("iva", 16m, 100m, 16m, false)], null);

    /// <summary>Con IVA del 16 % y, si se dice, retención de ISLR.</summary>
    private static FiscalDocument Purchase(string number, DateOnly date, decimal net, decimal? withholding, string? concept, string type = "purchasing.invoice")
    {
        FiscalTax vat = new("iva", 16m, net, net * 0.16m, false);
        return Document(type, number, date, net, Supplier, withholding is { } rate ? [vat, new("ret_islr", rate, net, net * rate / 100m, true)] : [vat], concept);
    }

    private static FiscalDocument Document(
        string type, string number, DateOnly date, decimal net, FiscalParty? party, FiscalTax[] taxes, string? concept) => new(
        Guid.CreateVersion7(), Company("special"), type, null, number, date, new DateTimeOffset(date, TimeOnly.MinValue, TimeSpan.Zero), "none", false, party,
        "VES", 1m, [new FiscalLine(1, "Producto", 1m, "unit", net, 0m, net, net * 1.16m, "ve.general", concept, taxes)], taxes,
        net, net * 0.16m, 0m, 0m, net * 1.16m, net * 1.16m, [], "{}");
}
