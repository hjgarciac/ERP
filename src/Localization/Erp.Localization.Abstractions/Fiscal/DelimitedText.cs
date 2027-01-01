using System.Text;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>Texto separado por un carácter, para abrirlo en una hoja de cálculo.</summary>
public static class DelimitedText
{
    public const string ContentType = "text/csv";

    /// <summary>UTF-8 con su marca: sin ella, la hoja de cálculo daña las tildes.</summary>
    /// <param name="rows">Celdas ya escritas; las que traen texto de un usuario pasan antes por <see cref="Protect"/>.</param>
    public static byte[] Encode(IEnumerable<IEnumerable<string>> rows, string delimiter)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            text.AppendJoin(delimiter, row.Select(c => Escape(c, delimiter))).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    /// <summary>El nombre de un tercero no se puede convertir en una fórmula al abrir el archivo en una hoja de cálculo.</summary>
    public static string Protect(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;
    }

    private static string Escape(string text, string delimiter) =>
        text.Contains(delimiter, StringComparison.Ordinal) || text.AsSpan().ContainsAny('"', '\r', '\n')
            ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : text;
}
