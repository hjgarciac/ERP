using System.Text.RegularExpressions;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Domain;

/// <summary>Formato común de códigos, nombres y textos opcionales.</summary>
internal static partial class StructureRules
{
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;
    public const int TimeZoneMaxLength = 64;

    /// <summary>En mayúsculas: «b1» y «B1» serían el mismo código para cualquiera.</summary>
    public static string? NormalizeCode(string? code) =>
        code?.Trim().ToUpperInvariant() is { } value && CodePattern().IsMatch(value) ? value : null;

    public static string? NormalizeName(string? name, int maxLength = NameMaxLength) =>
        name?.Trim() is { Length: > 0 } value && value.Length <= maxLength ? value : null;

    public static string? EmptyToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public static Error? Check(string? code, string? name) =>
        NormalizeCode(code) is null ? OrganizationErrors.CodeInvalid
        : NormalizeName(name) is null ? OrganizationErrors.NameRequired
        : null;

    /// <summary>Solo la forma; que la zona exista lo comprueba la base, que es quien calcula con ella.</summary>
    public static bool LooksLikeTimeZone(string? timeZone) =>
        timeZone is { Length: <= TimeZoneMaxLength } && TimeZonePattern().IsMatch(timeZone);

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9_.\-]{0,19}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^(UTC|[A-Z][A-Za-z_]+(/[A-Z][A-Za-z0-9_+\-]*){1,2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimeZonePattern();
}
