namespace Erp.Modules.Parties.Application;

/// <summary>Palabras que busca el usuario, en cualquier orden, como patrones de <c>LIKE</c>.</summary>
internal static class SearchTerms
{
    public const int MaxLength = 100;

    /// <summary>Más palabras no acotan más y sí cuestan.</summary>
    private const int MaxWords = 8;

    public static IReadOnlyList<string> Parse(string? text) =>
    [
        .. (text ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(WithoutNumberSeparators)
            .Take(MaxWords)
            .Select(w => "%" + w.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal) + "%"),
    ];

    /// <summary>«900.123.456-7» se guarda sin puntos ni guiones.</summary>
    private static string WithoutNumberSeparators(string word) =>
        word.Any(char.IsAsciiDigit) && word.All(c => char.IsAsciiDigit(c) || c is '.' or '-' or '/')
            ? string.Concat(word.Where(char.IsAsciiDigit))
            : word;
}
