using Erp.Localization.Abstractions.Packages;

namespace Erp.UnitTests.Localization.Packages;

/// <summary>Paquetes armados en memoria.</summary>
internal static class SamplePackages
{
    public static string Manifest(string code = "aa", string version = "1.0.0", string minCore = "1.0.0", string dependencies = "") =>
        $$"""
        {
          // Los archivos de un paquete admiten comentarios.
          "code": "{{code}}", "country": "AA", "version": "{{version}}", "minCoreVersion": "{{minCore}}",
          "dependencies": [{{dependencies}}],
          "formats": { "baseCurrency": "USD", "locale": "es", "timeZone": "Etc/UTC", "dateFormat": "yyyy-MM-dd" },
        }
        """;

    public static LocalizationPackage Parse(string manifest, params (string Path, string Content)[] seeds) =>
        LocalizationPackage.Parse(
            "prueba", seeds.Append(("manifest.json", manifest)).ToDictionary(s => s.Item1, s => s.Item2, StringComparer.Ordinal));

    public static string Rule(string code, decimal rate, string set = "taxes") =>
        FormattableString.Invariant(
            $$"""{ "set": "{{set}}", "code": "{{code}}", "priority": 1, "validFrom": "2020-01-01", "outcome": { "tax.code": "{{code}}", "tax.rate": {{rate}} } }""");
}
