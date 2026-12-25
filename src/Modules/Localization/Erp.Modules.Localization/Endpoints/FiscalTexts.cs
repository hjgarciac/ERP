using Erp.BuildingBlocks.Translations;
using Erp.Localization.Abstractions.Fiscal;
using Microsoft.AspNetCore.Http;

namespace Erp.Modules.Localization.Endpoints;

/// <summary>
/// Textos que aportan los paquetes de país (proveedores, sus datos y sus errores, obligaciones y reportes), en el idioma de la petición. El frontend no puede
/// traducirlos: no conoce los paquetes.
/// </summary>
internal sealed class FiscalTexts
{
    private const string Prefix = "localization.fiscal.";

    private readonly TranslationCatalog _translations;
    private readonly string _language;

    public FiscalTexts(HttpRequest request, TranslationCatalog translations)
    {
        _translations = translations;
        _language = translations.Resolve(
            request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1).Select(l => l.Value.Value));
    }

    public string Provider(string code) => Text($"{Prefix}providers.{code}") ?? code;

    public FiscalProviderFieldResponse Field(FiscalProviderField field) => new(
        field.Key,
        Text($"{Prefix}fields.{field.Key}") ?? field.Key,
        field.Required,
        field.Secret,
        [.. field.Options.Select(o => new FiscalFieldOptionResponse(o, Text($"{Prefix}fields.{field.Key}.options.{o}") ?? o))]);

    public string Obligation(string code) => Text("localization.obligations." + code) ?? code;

    public string Report(string code) => Text("localization.reports." + code) ?? code;

    public string ReportFormat(string report, string code) => Text($"localization.reports.{report}.formats.{code}") ?? code;

    /// <summary>Texto de un error propio del paquete del país.</summary>
    /// <returns><c>null</c> si no es de un paquete: ese lo traduce el frontend.</returns>
    public string? Error(string? code) => code is null ? null : Text("errors." + code);

    private string? Text(string key) => _translations.Find(_language, key);
}
