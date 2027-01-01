using Erp.Localization.Abstractions.Fiscal;

namespace Erp.Localization.Abstractions.Packages;

/// <summary>Errores de los datos de calendario, formatos de reportes, impresión y conservación de un paquete.</summary>
internal static class FiscalSeedRules
{
    private const int MaxEnding = 2;
    private const int MaxRetentionYears = 100;

    public static IEnumerable<string> Problems(PackageData data) =>
    [
        .. data.FiscalDeadlines.SelectMany(d => Of(d, data).Select(p => $"el vencimiento '{d.Key}' {p}")),
        .. data.ReportFormats.SelectMany(f => Of(f, data).Select(p => $"el formato '{f.Key}' {p}")),
        .. data.PrintFields.SelectMany(f => Of(f, data).Select(p => $"el campo de impresión '{f.Code}' {p}")),
        .. data.DocumentRetentions.SelectMany(r => Of(r).Select(p => $"la conservación de '{r.Key}' {p}")),
        .. data.DocumentRetentions.GroupBy(r => r.DocumentType, StringComparer.Ordinal)
            .Where(g => Overlap([.. g.OrderBy(r => r.ValidFrom)])).Select(g => $"los periodos de conservación de '{g.Key}' se solapan"),
    ];

    private static IEnumerable<string> Of(FiscalDeadlineSeed deadline, PackageData data)
    {
        if (deadline.PeriodEnd < deadline.PeriodStart)
        {
            yield return "termina antes de empezar";
        }

        if (deadline.DueDates.Values.Any(d => d < deadline.PeriodStart))
        {
            yield return "vence antes de que empiece su periodo";
        }

        if (deadline.DueDates.Keys.FirstOrDefault(e => !IsEnding(e)) is { } invalid)
        {
            yield return $"tiene una terminación inválida: '{invalid}'";
        }
        else if (FirstUncovered(deadline.DueDates) is { } uncovered)
        {
            yield return $"no dice cuándo vence para las identificaciones que terminan en {uncovered}";
        }

        foreach (var (attribute, values) in deadline.AppliesTo ?? new Dictionary<string, IReadOnlyList<string>>())
        {
            var known = data.FiscalAttributes.FirstOrDefault(a => a.Scope == FiscalAttributeScope.Company && a.Code == attribute);
            if (known is null || values.Count == 0 || (known.Options is { Count: > 0 } options && values.Except(options, StringComparer.Ordinal).Any()))
            {
                yield return $"pregunta por un valor de '{attribute}' que la empresa no puede tener";
            }
        }
    }

    private static bool IsEnding(string ending) =>
        ending == FiscalDeadlineSeed.AnyEnding || (ending.Length is >= 1 and <= MaxEnding && ending.All(char.IsAsciiDigit));

    /// <summary>Un dígito olvidado sería un vencimiento del que nadie avisa.</summary>
    private static string? FirstUncovered(IReadOnlyDictionary<string, DateOnly> dueDates) =>
        Enumerable.Range(0, 100).Select(n => FormattableString.Invariant($"{n:00}")).FirstOrDefault(n => SeededFiscalCalendar.FindEnding(dueDates, n) is null);

    private static IEnumerable<string> Of(ReportFormatSeed format, PackageData data)
    {
        if (format.Documents.Count == 0 || format.Documents.Values.Any(s => s is not (1 or -1)))
        {
            yield return "debe decir qué documentos lee, con 1 o -1";
        }

        if (format.Columns.Count == 0)
        {
            yield return "no tiene columnas";
        }

        if (TabularReport.DelimiterOf(format) is null || format.DecimalSeparator is not ("." or ","))
        {
            yield return "tiene un separador inválido";
        }

        if (format.Source != ReportSource.Taxes && (format.Taxes is not null || format.Withholding is not null))
        {
            yield return "solo puede filtrar impuestos si lee impuestos";
        }

        var taxes = (format.Taxes ?? []).Concat(format.Columns.SelectMany(c => c.Taxes ?? []));
        if (taxes.Except(data.Taxes.Select(t => t.Code), StringComparer.Ordinal).FirstOrDefault() is { } unknown)
        {
            yield return $"usa el impuesto '{unknown}', que el paquete no declara";
        }

        foreach (var (header, problem) in format.Columns.Select(c => (c.Header, Problem: Of(c, format.Source, data))).Where(c => c.Problem is not null))
        {
            yield return $"tiene la columna '{header}' {problem}";
        }
    }

    private static string? Of(ReportColumnSeed column, ReportSource source, PackageData data)
    {
        if (column.Field.StartsWith(ReportFields.PartyAttributePrefix, StringComparison.Ordinal))
        {
            var code = column.Field[ReportFields.PartyAttributePrefix.Length..];
            return data.FiscalAttributes.Any(a => a.Scope == FiscalAttributeScope.Party && a.Code == code) ? null : "con un atributo que el tercero no tiene";
        }

        if (!ReportFields.For(source).Contains(column.Field, StringComparer.Ordinal))
        {
            return $"con el dato '{column.Field}', que no existe o no sale de ahí";
        }

        var isMeasure = ReportFields.IsMeasure(column.Field);
        if (isMeasure && (column.Map is not null || column.Decimals is < 0 or > 4))
        {
            return "con un importe que no se puede traducir ni llevar más de 4 decimales";
        }

        var needsTaxes = source == ReportSource.Lines && column.Field is ReportFields.TaxBase or ReportFields.TaxAmount;
        return (column.Field == ReportFields.Constant) != (column.Value is not null) ? "con un texto fijo que falta o sobra"
            : needsTaxes && column.Taxes is not { Count: > 0 } ? "sin decir qué impuestos suma"
            : null;
    }

    private static IEnumerable<string> Of(PrintFieldSeed field, PackageData data)
    {
        if (field.DocumentTypes.Count == 0)
        {
            yield return "no dice en qué documentos sale";
        }

        var valid = field.Source switch
        {
            PrintFieldSource.Text => field.Field is null,
            PrintFieldSource.ProductCode => field.Field is null && field.Place == PrintFieldPlace.Line,
            PrintFieldSource.PartyContact => PartyContactFields.All.Contains(field.Field, StringComparer.Ordinal),
            PrintFieldSource.IssueTime => IsTimeFormat(field.Field),
            PrintFieldSource.Numbering => NumberingFields.All.Contains(field.Field, StringComparer.Ordinal),
            PrintFieldSource.CompanyAttribute => HasAttribute(FiscalAttributeScope.Company),
            PrintFieldSource.PartyAttribute => HasAttribute(FiscalAttributeScope.Party),
            _ => !string.IsNullOrEmpty(field.Field),
        };
        if (!valid)
        {
            yield return $"no puede leer '{field.Field}'";
        }

        if (field.Place == PrintFieldPlace.Line && field.Source != PrintFieldSource.ProductCode)
        {
            yield return "en una línea solo puede ir el código del producto";
        }

        bool HasAttribute(FiscalAttributeScope scope) => data.FiscalAttributes.Any(a => a.Scope == scope && a.Code == field.Field);
    }

    /// <summary>De más de una letra: .NET lee una sola como el nombre de un formato que depende del idioma.</summary>
    private static bool IsTimeFormat(string? format)
    {
        if (format is not { Length: > 1 })
        {
            return false;
        }

        try
        {
            _ = new TimeOnly(1, 2, 3).ToString(format, System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static IEnumerable<string> Of(DocumentRetentionSeed retention)
    {
        if (retention.Years is < 1 or > MaxRetentionYears)
        {
            yield return $"debe ser de 1 a {MaxRetentionYears} años";
        }

        if (retention.ValidTo < retention.ValidFrom)
        {
            yield return "termina antes de empezar";
        }
    }

    private static bool Overlap(IReadOnlyList<DocumentRetentionSeed> ordered) =>
        ordered.Zip(ordered.Skip(1)).Any(p => p.First.ValidTo is not { } end || end >= p.Second.ValidFrom);
}
