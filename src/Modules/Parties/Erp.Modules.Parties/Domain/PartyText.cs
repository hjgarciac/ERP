namespace Erp.Modules.Parties.Domain;

internal static class PartyText
{
    public static string? EmptyToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public static bool Fits(string? text, int maxLength) => text is null || text.Length <= maxLength;
}
