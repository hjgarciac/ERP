using Erp.BuildingBlocks.Translations;
using Erp.Modules.Catalog.Contracts.Products;

namespace Erp.Modules.Catalog.Application;

/// <summary>Categorías fiscales de todos los paquetes de localización instalados.</summary>
internal sealed class ProductTaxCategoryCatalog
{
    private readonly Dictionary<string, ProductTaxCategoryDefinition> _byKey = new(StringComparer.Ordinal);

    public ProductTaxCategoryCatalog(IEnumerable<ProductTaxCategoryDefinition> definitions, TranslationCatalog translations)
    {
        foreach (var definition in definitions)
        {
            if (!_byKey.TryAdd(definition.Key, definition))
            {
                throw new InvalidOperationException($"La categoría fiscal '{definition.Key}' está declarada más de una vez.");
            }

            if (translations.Find(TranslationCatalog.DefaultLanguage, definition.NameKey) is null)
            {
                throw new InvalidOperationException($"Falta la traducción '{definition.NameKey}'.");
            }
        }
    }

    public IReadOnlyCollection<ProductTaxCategoryDefinition> All => _byKey.Values;

    public bool Contains(string key) => _byKey.ContainsKey(key);
}
