using System.Globalization;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Results;
using static Erp.Localization.VE.Fiscal.VenezuelanFile;

namespace Erp.Localization.VE.Fiscal;

/// <summary>Renglón de un libro de IVA.</summary>
/// <param name="LastNumber">Último número de un resumen de ventas; <c>null</c> en un solo documento.</param>
internal sealed record VatBookRow(
    DateOnly Date, string Type, string? Number, string? ControlNumber, string? Corrected, string? Party, string? PartyId, VatFigures Figures)
{
    public string? LastNumber { get; init; }

    public decimal Withheld { get; init; }

    public string? Certificate { get; init; }
}

/// <summary>
/// Libro de IVA de un periodo, en bolívares: un renglón por documento, con una pareja de columnas por alícuota usada, y otro formato con el
/// resumen. Una retención va en el periodo de su comprobante: con su documento si es del mismo, o en un renglón propio.
/// </summary>
// TODO-LEGAL: columnas según guías de terceros sobre los artículos 70 a 78 del Reglamento del IVA, sin validar (docs/localization/VE-pendientes.md).
internal abstract class VatBook : ILegalReport
{
    private const string Detail = "detail";
    private const string Summary = "summary";
    private const string Separator = ";";

    /// <summary>La coma decimal y el punto y coma son los que espera la hoja de cálculo de ese país.</summary>
    private static readonly NumberFormatInfo Numbers = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = string.Empty };

    public abstract string Code { get; }

    public bool UsesMovements => false;

    public bool UsesDetails => true;

    public bool UsesCertificates => true;

    protected abstract IReadOnlyDictionary<string, string> TypeNames { get; }

    protected abstract FiscalCertificateSide Side { get; }

    protected abstract string PartyHeader { get; }

    protected abstract string ExemptHeader { get; }

    public IReadOnlyList<LegalReportFormat> GetFormats(CompanyProfile company, int year)
    {
        string[] types = [.. TypeNames.Keys];
        return [new(Detail, null, 1, types), new(Summary, null, 1, types)];
    }

    public Result<LegalReportFile> Generate(LegalReportInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Format is not (Detail or Summary))
        {
            return Result.Failure<LegalReportFile>(input.Format is null
                ? LegalReportErrors.FormatRequired
                : LegalReportErrors.FormatNotFound.With("format", input.Format).With("year", input.To.Year));
        }

        var documents = input.Documents.Where(d => d.Date >= input.From && d.Date <= input.To && TypeNames.ContainsKey(d.DocumentType))
            .OrderBy(d => d.Date).ThenBy(d => d.DocumentType, StringComparer.Ordinal).ThenBy(d => BookNumber.Of(d.Number)).ThenBy(d => d.Id);
        var rows = WithCertificates(Rows(documents), input);
        var content = DelimitedText.Encode(input.Format == Detail ? DetailOf(rows) : SummaryOf(rows), Separator);
        return Result.Success(new LegalReportFile(FileName($"{Code}-{input.Format}", input, "csv"), DelimitedText.ContentType, content));
    }

    /// <summary>Los renglones de los documentos, con el identificador del documento de cada uno; <c>null</c> si resume varios.</summary>
    protected abstract IEnumerable<(Guid? Document, VatBookRow Row)> Rows(IEnumerable<FiscalDocument> documents);

    protected VatBookRow RowOf(FiscalDocument document)
    {
        var type = TypeNames[document.DocumentType];
        var corrected = document.References.Count > 0 ? document.References[0] : null;
        var sign = document.DocumentType is PurchaseCreditNote or SaleCreditNote ? -1m : 1m;
        return new VatBookRow(
            document.External?.Date ?? document.Date,
            document.IsVoided ? $"{type} (anulada)" : type,
            document.External?.Number ?? document.Number,
            document.External?.ControlNumber ?? document.ControlNumber,
            corrected?.External?.Number ?? corrected?.Number,
            document.Party?.Name,
            document.Party.Rif() ?? document.Party?.IdNumber,
            document.IsVoided ? VatFigures.None : VatFigures.Of(document.Taxes, document.NetTotal, sign * document.ExchangeRate));
    }

    private List<VatBookRow> WithCertificates(IEnumerable<(Guid? Document, VatBookRow Row)> rows, LegalReportInput input)
    {
        var found = rows.ToList();
        var position = new Dictionary<Guid, int>();
        for (var i = 0; i < found.Count; i++)
        {
            if (found[i].Document is { } id)
            {
                position[id] = i;
            }
        }

        var result = found.ConvertAll(r => r.Row);
        foreach (var certificate in input.Certificates
                     .Where(c => c.Side == Side && c.TaxCode == VatWithholding && c.Date >= input.From && c.Date <= input.To)
                     .OrderBy(c => c.Date).ThenBy(c => c.Number, StringComparer.Ordinal).ThenBy(c => c.Id))
        {
            foreach (var document in certificate.Lines.GroupBy(l => l.DocumentId))
            {
                var withheld = document.Sum(l => l.Withheld);
                if (position.TryGetValue(document.Key, out var i))
                {
                    var row = result[i];
                    result[i] = row with
                    {
                        Withheld = row.Withheld + withheld,
                        Certificate = row.Certificate is null ? certificate.Number : $"{row.Certificate} / {certificate.Number}",
                    };
                    continue;
                }

                result.Add(new VatBookRow(
                    certificate.Date, "Comprobante de retención", null, null, document.First().Number, certificate.Party?.Name,
                    certificate.Party.Rif() ?? certificate.Party?.IdNumber, VatFigures.None) { Withheld = withheld, Certificate = certificate.Number });
            }
        }

        return result;
    }

    private IEnumerable<IEnumerable<string>> DetailOf(List<VatBookRow> rows)
    {
        var rates = RatesOf(rows);
        yield return
        [
            "N.º", "Fecha", "Tipo", "N.º de documento", "Hasta el N.º", "N.º de control", "Documento afectado", PartyHeader, "RIF o identificación",
            "Total con IVA", ExemptHeader, .. rates.SelectMany(r => new[] { BaseName(r), VatName(r) }), "IVA retenido", "N.º de comprobante",
        ];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            yield return
            [
                (i + 1).ToString(CultureInfo.InvariantCulture), Date(row.Date, "dd/MM/yyyy"), row.Type, Text(row.Number), Text(row.LastNumber), Text(row.ControlNumber),
                Text(row.Corrected), Text(row.Party), Text(row.PartyId), Amount(row.Figures.Total), Amount(row.Figures.Exempt),
                .. rates.SelectMany(r =>
                {
                    var vat = row.Figures.Rows.Where(v => v.Rate == r).ToList();
                    return new[] { Amount(vat.Sum(v => v.Base)), Amount(vat.Sum(v => v.Amount)) };
                }),
                Amount(row.Withheld), Text(row.Certificate),
            ];
        }
    }

    /// <summary>El resumen del mes, que debe coincidir con la declaración.</summary>
    private IEnumerable<IEnumerable<string>> SummaryOf(List<VatBookRow> rows)
    {
        yield return ["Concepto", "Base", "IVA"];
        yield return [ExemptHeader, Amount(rows.Sum(r => r.Figures.Exempt)), Amount(0)];
        foreach (var rate in RatesOf(rows))
        {
            var vat = rows.SelectMany(r => r.Figures.Rows).Where(v => v.Rate == rate).ToList();
            yield return [BaseName(rate), Amount(vat.Sum(v => v.Base)), Amount(vat.Sum(v => v.Amount))];
        }

        yield return
        [
            "Total", Amount(rows.Sum(r => r.Figures.Exempt + r.Figures.Rows.Sum(v => v.Base))), Amount(rows.Sum(r => r.Figures.Amount)),
        ];
        yield return ["IVA retenido", string.Empty, Amount(rows.Sum(r => r.Withheld))];
    }

    private static List<decimal> RatesOf(List<VatBookRow> rows) => [.. rows.SelectMany(r => r.Figures.Rows).Select(r => r.Rate).Distinct().Order()];

    private static string BaseName(decimal rate) => $"Base {rate.ToString("0.##", Numbers)} %";

    private static string VatName(decimal rate) => $"IVA {rate.ToString("0.##", Numbers)} %";

    private static string Amount(decimal value) => value.ToString("F2", Numbers);

    private static string Text(string? text) => DelimitedText.Protect(text ?? string.Empty);
}

/// <summary>Libro de compras. Una compra anulada aquí no sale: lo que se anuló fue nuestro registro, no la factura del proveedor.</summary>
internal sealed class PurchaseBook : VatBook
{
    public override string Code => "ve.purchase_book";

    protected override IReadOnlyDictionary<string, string> TypeNames { get; } = new SortedDictionary<string, string>(StringComparer.Ordinal)
    {
        [Purchase] = "Factura",
        [PurchaseCreditNote] = "Nota de crédito",
    };

    protected override FiscalCertificateSide Side => FiscalCertificateSide.Issued;

    protected override string PartyHeader => "Proveedor";

    protected override string ExemptHeader => "Compras exentas o no sujetas";

    protected override IEnumerable<(Guid? Document, VatBookRow Row)> Rows(IEnumerable<FiscalDocument> documents) =>
        documents.Where(d => !d.IsVoided).Select(d => ((Guid?)d.Id, RowOf(d)));
}

/// <summary>
/// Libro de ventas. Las facturas y los tiquetes a quien no tiene RIF se resumen por día y numeración continua; el resto va uno por uno, y lo
/// anulado con su número y en cero.
/// </summary>
internal sealed class SalesBook : VatBook
{
    public override string Code => "ve.sales_book";

    protected override IReadOnlyDictionary<string, string> TypeNames { get; } = new SortedDictionary<string, string>(StringComparer.Ordinal)
    {
        [SaleCreditNote] = "Nota de crédito",
        [SaleDebitNote] = "Nota de débito",
        [Sale] = "Factura",
        [PosTicket] = "Tiquete",
    };

    protected override FiscalCertificateSide Side => FiscalCertificateSide.Received;

    protected override string PartyHeader => "Cliente";

    protected override string ExemptHeader => "Ventas exentas o no sujetas";

    protected override IEnumerable<(Guid? Document, VatBookRow Row)> Rows(IEnumerable<FiscalDocument> documents)
    {
        (FiscalDocument Last, VatBookRow Row)? summary = null;
        foreach (var document in documents)
        {
            var summarized = document is { IsVoided: false, DocumentType: Sale or PosTicket } && document.Party.Rif() is null;
            if (summary is { } open)
            {
                if (summarized && open.Last.DocumentType == document.DocumentType && open.Last.Date == document.Date &&
                    BookNumber.Of(open.Last.Number).IsFollowedBy(BookNumber.Of(document.Number)))
                {
                    summary = (document, open.Row with { LastNumber = document.Number, Figures = Add(open.Row.Figures, RowOf(document).Figures) });
                    continue;
                }

                yield return (null, open.Row);
                summary = null;
            }

            var row = RowOf(document);
            if (summarized)
            {
                summary = (document, row with { Type = $"Resumen: {row.Type}", LastNumber = document.Number, Party = "Ventas a no contribuyentes", PartyId = null });
            }
            else
            {
                yield return (document.Id, row);
            }
        }

        if (summary is { } last)
        {
            yield return (null, last.Row);
        }
    }

    private static VatFigures Add(VatFigures a, VatFigures b) => new(
        a.Exempt + b.Exempt,
        [.. a.Rows.Concat(b.Rows).GroupBy(r => r.Rate).OrderBy(g => g.Key).Select(g => new VatRow(g.Key, g.Sum(r => r.Base), g.Sum(r => r.Amount)))]);
}

/// <summary>Número de un documento como lo cuenta una persona: el prefijo y las cifras del final, para que el 10 vaya después del 9.</summary>
internal readonly record struct BookNumber(string Prefix, decimal Value) : IComparable<BookNumber>
{
    /// <summary>Lo que cabe en un <see cref="decimal"/>.</summary>
    private const int MaxDigits = 28;

    public static BookNumber Of(string? number)
    {
        var text = number ?? string.Empty;
        var start = text.Length;
        while (start > 0 && text.Length - start < MaxDigits && char.IsAsciiDigit(text[start - 1]))
        {
            start--;
        }

        return new BookNumber(text[..start], start == text.Length ? 0 : decimal.Parse(text[start..], CultureInfo.InvariantCulture));
    }

    public bool IsFollowedBy(BookNumber next) => Prefix == next.Prefix && next.Value == Value + 1;

    public int CompareTo(BookNumber other) =>
        string.CompareOrdinal(Prefix, other.Prefix) is var order and not 0 ? order : Value.CompareTo(other.Value);
}
