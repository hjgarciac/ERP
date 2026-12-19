namespace Erp.Modules.Catalog.Application;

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
            .Take(MaxWords)
            .Select(w => "%" + w.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal) + "%"),
    ];
}
