using System.Globalization;
using System.Text;

namespace Erp.Modules.Sales.Domain;

/// <summary>
/// Lo que el usuario escribe para encontrar un documento por su número, sin exigir mayúsculas ni separadores:
/// «PRB-7», «prb7» y «7» encuentran la PRB-7; «PRB» encuentra toda esa serie.
/// </summary>
/// <param name="Numbers">
/// Consecutivos posibles (los dígitos finales y sus sufijos, por si el prefijo termina en dígito); vacío = cualquiera.
/// </param>
/// <param name="Pattern">
/// Expresión regular (sin distinguir mayúsculas) sobre el número completo; <c>null</c> = basta el consecutivo.
/// </param>
public sealed record DocumentNumberSearch(IReadOnlyList<long> Numbers, string? Pattern)
{
    /// <summary>Más largo no es un número de documento: no encuentra nada.</summary>
    public const int MaxLength = 60;

    private const string Separators = "[^[:alnum:]]*";

    /// <summary><c>null</c> si no hay letras ni dígitos que buscar (el filtro no aplica).</summary>
    public static DocumentNumberSearch? Parse(string? text)
    {
        var typed = new string((text ?? string.Empty).Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        if (typed.Length == 0)
        {
            return null;
        }

        if (typed.Length > MaxLength)
        {
            return new DocumentNumberSearch([], "^$");
        }

        var digits = typed.Length - typed.AsSpan().TrimEnd("0123456789").Length;
        if (digits == typed.Length)
        {
            // Solo dígitos: el consecutivo, de cualquier serie.
            return long.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var only)
                ? new DocumentNumberSearch([only], null)
                : new DocumentNumberSearch([], "^$");
        }

        var numbers = new List<long>();
        for (var start = typed.Length - digits; start < typed.Length; start++)
        {
            if (long.TryParse(typed.AsSpan(start), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && !numbers.Contains(number))
            {
                numbers.Add(number);
            }
        }

        var pattern = new StringBuilder("^");
        pattern.AppendJoin(Separators, typed.ToCharArray());
        pattern.Append(digits == 0 ? Separators + "[0-9]+$" : "$");
        return new DocumentNumberSearch(numbers, pattern.ToString());
    }
}
