using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Catalog.Contracts.Products;

/// <summary>Categoría fiscal que un paquete de localización define para los productos; sus reglas de impuestos la usan por su clave.</summary>
public sealed partial record ProductTaxCategoryDefinition
{
    public const int KeyMaxLength = 60;

    /// <summary>Define la categoría; su clave no cambia nunca.</summary>
    /// <param name="key"><c>grupo.nombre</c> en minúsculas; estable: lo guardan los productos.</param>
    public ProductTaxCategoryDefinition(string key)
    {
        if (key is not { Length: <= KeyMaxLength } || !KeyPattern().IsMatch(key))
        {
            throw new ArgumentException($"Categoría fiscal '{key}' inválida: debe ser grupo.nombre en minúsculas (a-z, 0-9, _).", nameof(key));
        }

        Key = key;
    }

    public string Key { get; }

    /// <summary>Clave del nombre visible, que el paquete aporta con <c>AddTranslations</c>.</summary>
    public string NameKey => "catalog.tax_categories." + Key;

    [GeneratedRegex(@"^[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}

public static class ProductTaxCategoryServiceCollectionExtensions
{
    public static IServiceCollection AddProductTaxCategories(
        this IServiceCollection services, params ProductTaxCategoryDefinition[] definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            services.AddSingleton(definition);
        }

        return services;
    }
}
