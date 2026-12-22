using Erp.BuildingBlocks.Translations;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Catalog.Contracts.Products;

namespace Erp.Modules.Catalog.Application;

/// <summary>Categorías fiscales de todos los paquetes de localización instalados.</summary>
internal sealed class ProductTaxCategoryCatalog
{
    private readonly Dictionary<(ProductTaxCategoryKind Kind, string Key), ProductTaxCategoryDefinition> _byKey = [];

    public ProductTaxCategoryCatalog(IEnumerable<ProductTaxCategoryDefinition> definitions, TranslationCatalog translations)
    {
        foreach (var definition in definitions)
        {
            if (!_byKey.TryAdd((definition.Kind, definition.Key), definition))
            {
                throw new InvalidOperationException($"La categoría fiscal '{definition.Key}' está declarada más de una vez.");
            }

            if (translations.Find(TranslationCatalog.DefaultLanguage, definition.NameKey) is null)
            {
                throw new InvalidOperationException($"Falta la traducción '{definition.NameKey}'.");
            }
        }
    }

    public IEnumerable<ProductTaxCategoryDefinition> Of(ProductTaxCategoryKind kind) => _byKey.Values.Where(c => c.Kind == kind);

    /// <summary>Las que declaran en sus semillas los paquetes instalados.</summary>
    public static IEnumerable<ProductTaxCategoryDefinition> FromPackages(LocalizationRegistry registry) =>
        registry.Packages.SelectMany(p => p.Data.ProductTaxCategories.Select(c => new ProductTaxCategoryDefinition(c.Code))
            .Concat(p.Data.ProductWithholdingCategories.Select(c => new ProductTaxCategoryDefinition(c.Code, ProductTaxCategoryKind.Withholding))));

    public bool Contains(ProductTaxCategoryKind kind, string key) => _byKey.ContainsKey((kind, key));
}
