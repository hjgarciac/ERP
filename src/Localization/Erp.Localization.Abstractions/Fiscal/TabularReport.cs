using System.Globalization;
using System.Text;
using Erp.Localization.Abstractions.Packages;
using Erp.SharedKernel.Results;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>
/// Escribe un <see cref="ReportFormatSeed"/> en CSV. Los importes van en la moneda de la empresa, con la tasa de cada documento: se
/// suman exactos y se redondean una sola vez, al final. Los documentos anulados no cuentan.
/// </summary>
internal static class TabularReport
{
    private const string Any = "*";
    private const char KeySeparator = '\u001f';

    public static Result<LegalReportFile> Write(ReportFormatSeed format, LegalReportInput input, PackageData data, string fileName)
    {
        var rows = new Dictionary<string, Row>(StringComparer.Ordinal);
        var documents = input.Documents
            .Where(d => !d.IsVoided && d.Date >= input.From && d.Date <= input.To && format.Documents.ContainsKey(d.DocumentType))
            .OrderBy(d => d.Date).ThenBy(d => d.DocumentType, StringComparer.Ordinal).ThenBy(d => d.Number, StringComparer.Ordinal).ThenBy(d => d.Id);
        foreach (var document in documents)
        {
            foreach (var item in Items(format, document))
            {
                var texts = Texts(format, input, data, document, item);
                if (texts.IsFailure)
                {
                    return Result.Failure<LegalReportFile>(texts.Error);
                }

                var key = string.Join(KeySeparator, texts.Value);
                if (!rows.TryGetValue(key, out var row))
                {
                    rows[key] = row = new Row(texts.Value, new decimal[format.Columns.Count]);
                }

                row.Documents.Add(document.Id);
                var factor = format.Documents[document.DocumentType] * document.ExchangeRate;
                for (var i = 0; i < format.Columns.Count; i++)
                {
                    row.Sums[i] += Amount(format.Columns[i], item) * factor;
                }
            }
        }

        return Result.Success(new LegalReportFile(fileName, "text/csv", Encode(format, rows.Values)));
    }

    /// <summary>El separador de columnas del formato.</summary>
    /// <returns><c>null</c> si no es válido.</returns>
    public static string? DelimiterOf(ReportFormatSeed format) => format.Delimiter switch
    {
        "\\t" or "\t" => "\t",
        { Length: 1 } single when !char.IsLetterOrDigit(single[0]) && single[0] is not ('"' or '\r' or '\n') => single,
        _ => null,
    };

    private static IEnumerable<Item> Items(ReportFormatSeed format, FiscalDocument document) => format.Source == ReportSource.Taxes
        ? document.Taxes
            .Where(t => (format.Taxes?.Contains(t.Code, StringComparer.Ordinal) ?? true) && (format.Withholding is null || format.Withholding == t.Withholding))
            .Select(t => new Item(null, t))
        : document.Lines.Select(l => new Item(l, null));

    private static decimal Amount(ReportColumnSeed column, Item item) => column.Field switch
    {
        ReportFields.Net => item.Line!.Net,
        ReportFields.TaxBase => TaxesOf(column, item).Sum(t => t.Base),
        ReportFields.TaxAmount => TaxesOf(column, item).Sum(t => t.Amount),
        _ => 0,
    };

    private static IEnumerable<FiscalTax> TaxesOf(ReportColumnSeed column, Item item) =>
        (item.Tax is { } tax ? [tax] : item.Line!.Taxes).Where(t => column.Taxes?.Contains(t.Code, StringComparer.Ordinal) ?? true);

    private static Result<string[]> Texts(
        ReportFormatSeed format, LegalReportInput input, PackageData data, FiscalDocument document, Item item)
    {
        var texts = new string[format.Columns.Count];
        for (var i = 0; i < texts.Length; i++)
        {
            var column = format.Columns[i];
            if (ReportFields.IsMeasure(column.Field))
            {
                texts[i] = string.Empty;
                continue;
            }

            var value = Text(column, format, input, document, item);
            if (column.Field == ReportFields.PartyIdType && value.Length > 0)
            {
                // El código interno no es un código oficial: mejor sin reporte que con uno que el organismo devuelve.
                if (data.IdTypes.FirstOrDefault(t => t.Code == value) is not { } type)
                {
                    return Unmapped(column, value, document);
                }

                value = type.LegalCode;
            }

            if (column.Map is { } map && !map.TryGetValue(value, out value!) && !map.TryGetValue(Any, out value!))
            {
                return Unmapped(column, Text(column, format, input, document, item), document);
            }

            texts[i] = value;
        }

        return Result.Success(texts);
    }

    private static Result<string[]> Unmapped(ReportColumnSeed column, string value, FiscalDocument document) => Result.Failure<string[]>(
        LegalReportErrors.ValueUnmapped.With("column", column.Header).With("value", value).With("document", document.Number ?? document.Id.ToString()));

    private static string Text(ReportColumnSeed column, ReportFormatSeed format, LegalReportInput input, FiscalDocument document, Item item)
    {
        if (column.Field.StartsWith(ReportFields.PartyAttributePrefix, StringComparison.Ordinal))
        {
            return string.Join(';', document.Party?.TaxAttributes[column.Field[ReportFields.PartyAttributePrefix.Length..]] ?? []);
        }

        return column.Field switch
        {
            ReportFields.Constant => column.Value!,
            ReportFields.Year => input.To.Year.ToString(CultureInfo.InvariantCulture),
            ReportFields.PeriodStart => Date(input.From),
            ReportFields.PeriodEnd => Date(input.To),
            ReportFields.DocumentType => document.DocumentType,
            ReportFields.LegalType => document.LegalType ?? string.Empty,
            ReportFields.Number => document.Number ?? string.Empty,
            ReportFields.Date => Date(document.Date),
            ReportFields.Currency => document.Currency,
            ReportFields.PartyIdType => document.Party?.IdType ?? string.Empty,
            ReportFields.PartyIdNumber => document.Party?.IdNumber ?? string.Empty,
            ReportFields.PartyCheckDigit => document.Party?.CheckDigit ?? string.Empty,
            ReportFields.PartyName => document.Party?.Name ?? string.Empty,
            ReportFields.TaxCategory => item.Line!.TaxCategory ?? string.Empty,
            ReportFields.WithholdingCategory => item.Line!.WithholdingCategory ?? string.Empty,
            ReportFields.Tax => item.Tax!.Code,
            ReportFields.TaxRate => item.Tax!.Rate.ToString("0.######", Numbers(format)),
            _ => throw new InvalidOperationException($"Dato desconocido: {column.Field}."),
        };

        string Date(DateOnly date) => date.ToString(format.DateFormat, CultureInfo.InvariantCulture);
    }

    private static byte[] Encode(ReportFormatSeed format, IEnumerable<Row> rows)
    {
        var delimiter = DelimiterOf(format)!;
        var numbers = Numbers(format);
        var csv = new StringBuilder();
        if (format.IncludeHeader)
        {
            csv.AppendJoin(delimiter, format.Columns.Select(c => Escape(c.Header, delimiter))).Append("\r\n");
        }

        var hasMeasures = format.Columns.Any(c => ReportFields.IsMeasure(c.Field) && c.Field != ReportFields.Documents);
        foreach (var row in rows)
        {
            // Una compra y su nota crédito por el total se cancelan: no hay nada que informar.
            if (hasMeasures && row.Sums.All(s => s == 0))
            {
                continue;
            }

            csv.AppendJoin(delimiter, format.Columns.Select((c, i) => Escape(Cell(c, row, i), delimiter))).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];

        string Cell(ReportColumnSeed column, Row row, int index) => column.Field switch
        {
            ReportFields.Documents => row.Documents.Count.ToString(CultureInfo.InvariantCulture),
            _ when ReportFields.IsMeasure(column.Field) => decimal.Round(row.Sums[index], column.Decimals, MidpointRounding.AwayFromZero)
                .ToString("F" + column.Decimals.ToString(CultureInfo.InvariantCulture), numbers),
            _ => Protect(row.Texts[index]),
        };
    }

    private static NumberFormatInfo Numbers(ReportFormatSeed format)
    {
        var numbers = (NumberFormatInfo)NumberFormatInfo.InvariantInfo.Clone();
        numbers.NumberDecimalSeparator = format.DecimalSeparator;
        return numbers;
    }

    /// <summary>El nombre de un tercero no se puede convertir en una fórmula al abrir el archivo en una hoja de cálculo.</summary>
    private static string Protect(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;

    private static string Escape(string text, string delimiter) =>
        text.Contains(delimiter, StringComparison.Ordinal) || text.AsSpan().ContainsAny('"', '\r', '\n')
            ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : text;

    /// <summary>Una línea o un impuesto, según el formato.</summary>
    private readonly record struct Item(FiscalLine? Line, FiscalTax? Tax);

    private sealed record Row(string[] Texts, decimal[] Sums)
    {
        public HashSet<Guid> Documents { get; } = [];
    }
}
