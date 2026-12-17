namespace Erp.Modules.Catalog;

public sealed class CatalogOptions
{
    public const string SectionName = "Catalog";

    /// <summary>Categorías fiscales de ejemplo, para probar la ficha sin ningún paquete de país. Solo en Development.</summary>
    public bool SampleTaxCategories { get; init; }
}
