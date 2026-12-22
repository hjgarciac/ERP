using System.Globalization;
using System.Text;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Textos traducidos para un archivo: la clave, o la clave tal cual si no hay traducción.</summary>
public delegate string Translate(string key);

/// <summary>CSV que abre bien Excel en el idioma del usuario: con «,» decimal se separa con «;».</summary>
internal sealed class CsvTableWriter(TextWriter writer, char decimalSeparator)
{
    private readonly char _delimiter = decimalSeparator == ',' ? ';' : ',';

    /// <summary>Separador decimal de un idioma: la app corre sin datos de cultura (InvariantGlobalization).</summary>
    public static char DecimalSeparatorOf(string language) =>
        language.StartsWith("es", StringComparison.OrdinalIgnoreCase) || language.StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? ',' : '.';

    public static Encoding Encoding { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    public void WriteRow(IEnumerable<object?> values)
    {
        var first = true;
        foreach (var value in values)
        {
            if (!first)
            {
                writer.Write(_delimiter);
            }

            first = false;
            writer.Write(Escape(Format(value)));
        }

        writer.Write("\r\n");
    }

    private string Format(object? value) => value switch
    {
        null => string.Empty,
        string text => Protect(text),
        decimal number => Number(number.ToString(CultureInfo.InvariantCulture)),
        double number => Number(number.ToString("R", CultureInfo.InvariantCulture)),
        int or long => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeOffset instant => instant.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        _ => Protect(value.ToString() ?? string.Empty),
    };

    private string Number(string invariant) => decimalSeparator == '.' ? invariant : invariant.Replace('.', decimalSeparator);

    /// <summary>Un texto que empieza como fórmula se neutraliza: abrir el archivo no debe ejecutar nada (inyección CSV).</summary>
    private static string Protect(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;

    private string Escape(string text) =>
        text.AsSpan().IndexOfAny([_delimiter, '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
}

/// <summary>Plantilla xlsx de una importación: hoja de datos con validaciones y hoja de instrucciones.</summary>
internal static class ImportTemplate
{
    private const int MaxInlineList = 250;

    public static void Write(Stream output, ImportDefinition definition, Translate translate)
    {
        using var xlsx = new XlsxStreamWriter(output);
        var fields = definition.Fields;
        var data = xlsx.AddSheet(
            translate("imports.template.data_sheet"),
            [.. fields.Select(f => Math.Max(14, Math.Min(40, f.Name.Length + 4.0)))],
            [.. fields.Select(f => f.Kind == ImportFieldKind.Text ? XlsxStreamWriter.TextStyle : f.Kind == ImportFieldKind.Date ? XlsxStreamWriter.DateStyle : 0u)]);
        data.WriteRow(fields.Select(f => XlsxValue.Header(f.Name)));

        // Las listas largas no caben en la fórmula (255 caracteres): van a una hoja oculta.
        var lists = new List<(int Column, IReadOnlyList<string> Values)>();
        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            var title = translate(definition.FieldNameKey(field.Name));
            var help = translate(definition.FieldHelpKey(field.Name));
            string? source = null;
            if (field.Kind == ImportFieldKind.Choice && string.Join(',', field.Choices).Length > MaxInlineList)
            {
                lists.Add((i, field.Choices));
                var column = XlsxStreamWriter.SheetWriter.ColumnName(lists.Count - 1);
                source = $"'{ListsSheet(translate)}'!${column}$1:${column}${field.Choices.Count}";
            }

            data.AddValidation(new ColumnValidation(i, field, title, help, source));
        }

        data.Close();
        WriteInstructions(xlsx, definition, translate);
        if (lists.Count > 0)
        {
            var sheet = xlsx.AddSheet(ListsSheet(translate), hidden: true, freezeHeader: false);
            for (var row = 0; row < lists.Max(l => l.Values.Count); row++)
            {
                sheet.WriteRow(lists.Select(l => (XlsxValue)l.Values.ElementAtOrDefault(row)));
            }
        }
    }

    private static string ListsSheet(Translate translate) => translate("imports.template.lists_sheet");

    private static void WriteInstructions(XlsxStreamWriter xlsx, ImportDefinition definition, Translate translate)
    {
        var sheet = xlsx.AddSheet(translate("imports.template.instructions_sheet"), [28, 30, 14, 16, 36, 60], freezeHeader: false);
        sheet.WriteRow([XlsxValue.Header(translate(definition.NameKey))]);
        foreach (var line in new[] { "imports.template.instructions_1", "imports.template.instructions_2", "imports.template.instructions_3", "imports.template.instructions_4" })
        {
            sheet.WriteRow([translate(line)]);
        }

        sheet.WriteRow([]);
        string[] columns = ["column", "name", "required", "type", "format", "description"];
        sheet.WriteRow(columns.Select(c => XlsxValue.Header(translate("imports.template.header." + c))));
        foreach (var field in definition.Fields)
        {
            sheet.WriteRow(Describe(definition, field, translate), XlsxStreamWriter.WrapStyle);
        }

        if (definition.Options.Count > 0)
        {
            sheet.WriteRow([]);
            sheet.WriteRow([XlsxValue.Header(translate("imports.template.options_title"))]);
            foreach (var option in definition.Options)
            {
                sheet.WriteRow(Describe(definition, option, translate), XlsxStreamWriter.WrapStyle);
            }
        }
    }

    private static XlsxValue[] Describe(ImportDefinition definition, ImportField field, Translate translate) =>
    [
        field.Name,
        translate(definition.FieldNameKey(field.Name)),
        translate(field.Required ? "imports.template.yes" : "imports.template.no"),
        translate("imports.template.kind." + field.Kind.ToString().ToLowerInvariant()),
        Format(field, translate),
        translate(definition.FieldHelpKey(field.Name)),
    ];

    // Sustituye {0} sin string.Format: si falta la traducción llega la clave, que no tiene marcador.
    private static string WithValue(string text, int value) =>
        text.Replace("{0}", value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private static string Format(ImportField field, Translate translate)
    {
        var text = field.Kind switch
        {
            ImportFieldKind.Text => WithValue(translate("imports.template.format.text"), field.MaxLength),
            ImportFieldKind.Number => WithValue(translate("imports.template.format.decimal"), field.Scale ?? 0),
            ImportFieldKind.Date => translate("imports.template.format.date"),
            ImportFieldKind.Boolean => translate("imports.template.format.boolean"),
            ImportFieldKind.Choice => string.Join(", ", field.Choices),
            _ => string.Empty,
        };
        if (field.Minimum is not null || field.Maximum is not null)
        {
            text += $" [{field.Minimum?.ToString(CultureInfo.InvariantCulture) ?? "…"} – {field.Maximum?.ToString(CultureInfo.InvariantCulture) ?? "…"}]";
        }

        return field.Example is { } example ? $"{text} ({translate("imports.template.example")}: {example})" : text;
    }
}
