namespace Erp.Modules.Catalog;

/// <summary>Permisos del módulo (contrato estable con los roles guardados y la UI).</summary>
public static class CatalogPermissions
{
    public const string ProductsRead = "catalog.products.read";

    /// <summary>También las unidades de medida y las categorías.</summary>
    public const string ProductsWrite = "catalog.products.write";

    public const string PricesRead = "catalog.prices.read";
    public const string PricesWrite = "catalog.prices.write";
}
