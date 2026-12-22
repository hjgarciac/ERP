using System.Globalization;
using System.Text.RegularExpressions;

namespace Erp.Localization.Abstractions.Packages;

/// <summary>
/// Versión semántica (<c>MAYOR.MENOR.PARCHE</c>). En un paquete: parche = corrige sin cambiar datos vigentes; menor = datos o
/// extensiones nuevas; mayor = exige que alguien decida al actualizar.
/// </summary>
public sealed partial record SemanticVersion(int Major, int Minor, int Patch) : IComparable<SemanticVersion>
{
    public static SemanticVersion Parse(string text) =>
        TryParse(text, out var version) ? version : throw new FormatException($"Versión '{text}' inválida: debe ser MAYOR.MENOR.PARCHE.");

    public static bool TryParse(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SemanticVersion? version)
    {
        version = null;
        if (text is null || Pattern().Match(text) is not { Success: true } match ||
            !int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out var minor) ||
            !int.TryParse(match.Groups[3].Value, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch);
        return true;
    }

    public int CompareTo(SemanticVersion? other) =>
        other is null ? 1 : (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));

    public static bool operator <(SemanticVersion left, SemanticVersion right) => Compare(left, right) < 0;

    public static bool operator >(SemanticVersion left, SemanticVersion right) => Compare(left, right) > 0;

    public static bool operator <=(SemanticVersion left, SemanticVersion right) => Compare(left, right) <= 0;

    public static bool operator >=(SemanticVersion left, SemanticVersion right) => Compare(left, right) >= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");

    private static int Compare(SemanticVersion? left, SemanticVersion? right) =>
        left is null ? (right is null ? 0 : -1) : left.CompareTo(right);

    [GeneratedRegex(@"^(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
