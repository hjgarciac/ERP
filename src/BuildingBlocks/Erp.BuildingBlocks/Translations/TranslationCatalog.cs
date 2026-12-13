using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.BuildingBlocks.Translations;

/// <summary>Textos de un módulo en un idioma.</summary>
public sealed record TranslationSet(string Language, IReadOnlyDictionary<string, string> Texts);

/// <summary>
/// Textos que la Api entrega ya traducidos. Cada módulo trae los suyos en <c>Translations/{idioma}.json</c>; los que
/// traduce el frontend no pasan por aquí.
/// </summary>
public sealed class TranslationCatalog
{
    public const string DefaultLanguage = "es-CO";

    private readonly Dictionary<string, Dictionary<string, string>> _byLanguage = new(StringComparer.OrdinalIgnoreCase);

    public TranslationCatalog(IEnumerable<TranslationSet> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);
        _byLanguage[DefaultLanguage] = new(StringComparer.Ordinal);
        foreach (var set in sets)
        {
            if (!_byLanguage.TryGetValue(set.Language, out var texts))
            {
                _byLanguage[set.Language] = texts = new(StringComparer.Ordinal);
            }

            foreach (var (key, text) in set.Texts)
            {
                if (!texts.TryAdd(key, text))
                {
                    throw new InvalidOperationException($"La traducción '{key}' ({set.Language}) está declarada más de una vez.");
                }
            }
        }
    }

    public IReadOnlyCollection<string> Languages => _byLanguage.Keys;

    /// <summary>El primer idioma disponible de los pedidos (o uno de la misma lengua); si no hay, el idioma por defecto.</summary>
    /// <param name="requested">Códigos de idioma, por preferencia.</param>
    public string Resolve(IEnumerable<string?> requested)
    {
        ArgumentNullException.ThrowIfNull(requested);
        foreach (var language in requested.OfType<string>())
        {
            var match = _byLanguage.Keys.FirstOrDefault(l => string.Equals(l, language, StringComparison.OrdinalIgnoreCase))
                ?? _byLanguage.Keys.FirstOrDefault(l => string.Equals(Primary(l), Primary(language), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return DefaultLanguage;
    }

    /// <summary>El texto en ese idioma o en el idioma por defecto; <c>null</c> si no existe en ninguno.</summary>
    public string? Find(string language, string key) =>
        _byLanguage.TryGetValue(language, out var texts) && texts.TryGetValue(key, out var text)
            ? text
            : _byLanguage[DefaultLanguage].GetValueOrDefault(key);

    private static string Primary(string language) => language.Split('-', 2)[0];
}

public static class TranslationExtensions
{
    private const string ResourceFolder = ".Translations.";

    /// <summary>Añade los textos que el ensamblado trae incrustados en <c>Translations/{idioma}.json</c>.</summary>
    public static IServiceCollection AddTranslations(this IServiceCollection services, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            var start = resource.LastIndexOf(ResourceFolder, StringComparison.Ordinal);
            if (start < 0 || !resource.EndsWith(".json", StringComparison.Ordinal))
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resource)!;
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                ?? throw new InvalidOperationException($"El recurso {resource} está vacío.");
            services.AddSingleton(new TranslationSet(resource[(start + ResourceFolder.Length)..^".json".Length], texts));
        }

        services.TryAddSingleton<TranslationCatalog>();
        return services;
    }
}
