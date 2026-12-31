using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Catalog.Contracts.Products;

/// <summary>Para qué clasifica al producto una categoría fiscal.</summary>
public enum ProductTaxCategoryKind
{
    /// <summary>Impuestos que se suman.</summary>
    Tax = 1,

    /// <summary>Concepto con que se le practican retenciones.</summary>
    Withholding = 2,
}

/// <summary>Categoría fiscal que un paquete de localización define para los productos; sus reglas de impuestos la usan por su clave.</summary>
public sealed partial record ProductTaxCategoryDefinition
{
    public const int KeyMaxLength = 60;

    /// <summary>Define la categoría; su clave no cambia nunca.</summary>
    /// <param name="key"><c>grupo.nombre</c> en minúsculas; estable: lo guardan los productos.</param>
    /// <param name="kind">Para qué sirve.</param>
    public ProductTaxCategoryDefinition(string key, ProductTaxCategoryKind kind = ProductTaxCategoryKind.Tax)
    {
        if (key is not { Length: <= KeyMaxLength } || !KeyPattern().IsMatch(key))
        {
            throw new ArgumentException($"Categoría fiscal '{key}' inválida: debe ser grupo.nombre en minúsculas (a-z, 0-9, _).", nameof(key));
        }

        (Key, Kind) = (key, kind);
    }

    public string Key { get; }

    public ProductTaxCategoryKind Kind { get; }

    /// <summary>País del paquete que la define; <c>null</c> = de ninguno: se ofrece siempre.</summary>
    public string? Country { get; init; }

    /// <summary>Clave del nombre visible, que el paquete aporta con <c>AddTranslations</c>.</summary>
    public string NameKey => (Kind == ProductTaxCategoryKind.Tax ? "catalog.tax_categories." : "catalog.withholding_categories.") + Key;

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
