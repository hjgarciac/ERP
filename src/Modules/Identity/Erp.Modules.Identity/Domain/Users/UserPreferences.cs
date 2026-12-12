using System.Text.RegularExpressions;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Domain.Users;

/// <summary>Idioma (BCP 47) y zona horaria (IANA) de un usuario.</summary>
public sealed partial record UserPreferences
{
    // Con globalización invariante, Windows no traduce nombres IANA, y una imagen mínima puede no traer tzdata: solo se
    // contrasta con el sistema donde este conoce zonas IANA.
    private static readonly bool SystemKnowsIanaZones = TimeZoneInfo.TryFindSystemTimeZoneById("America/New_York", out _);

    private UserPreferences(string language, string timeZone)
    {
        Language = language;
        TimeZone = timeZone;
    }

    public string Language { get; }

    public string TimeZone { get; }

    public static Result<UserPreferences> Create(string? language, string? timeZone)
    {
        if (!IsValidLanguage(language))
        {
            return Result.Failure<UserPreferences>(UserErrors.LanguageInvalid);
        }

        return IsValidTimeZone(timeZone)
            ? Result.Success(new UserPreferences(language!, timeZone!))
            : Result.Failure<UserPreferences>(UserErrors.TimeZoneInvalid);
    }

    public static bool IsValidLanguage(string? language) =>
        language is { Length: <= UserErrors.LanguageMaxLength } && LanguagePattern().IsMatch(language);

    public static bool IsValidTimeZone(string? timeZone) =>
        timeZone is { Length: <= UserErrors.TimeZoneMaxLength } &&
        TimeZonePattern().IsMatch(timeZone) &&
        (!SystemKnowsIanaZones || TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _));

    [GeneratedRegex("^[a-z]{2,3}(-[A-Z][a-z]{3})?(-([A-Z]{2}|[0-9]{3}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex LanguagePattern();

    [GeneratedRegex("^(UTC|[A-Z][A-Za-z_]+(/[A-Z][A-Za-z0-9_+-]*){1,2})$", RegexOptions.CultureInvariant)]
    private static partial Regex TimeZonePattern();
}
