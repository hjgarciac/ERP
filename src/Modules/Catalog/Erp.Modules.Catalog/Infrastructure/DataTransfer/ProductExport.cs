using Erp.BuildingBlocks.DataTransfer;
using Erp.Modules.Catalog.Application;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Infrastructure;

namespace Erp.Modules.Catalog.Infrastructure.DataTransfer;

/// <summary>Exportación de la lista de productos, con sus mismos filtros. Las columnas son las de la plantilla de importación.</summary>
internal sealed class ProductExport(CatalogQueries queries) : IExportSource
{
    public static readonly ExportDefinition Definition = new(
        "catalog.products",
        CatalogPermissions.ProductsRead,
        [
            new("sku"), new("name"), new("type"), new("base_unit"), new("tracks_lots"), new("tracks_serials"), new("tracks_expiry"),
            new("is_weighable"), new("costing_method"), new("tax_category"), new("withholding_category"), new("is_active"),
        ])
    {
        Parameters = ["search", "categoryId", "type", "isActive"],
    };

    public async IAsyncEnumerable<object?[]> ReadAsync(
        IReadOnlyDictionary<string, string> parameters, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var filter = new ProductFilter(
            ExportParameters.Text(parameters, "search"), ExportParameters.Id(parameters, "categoryId"),
            ProductNames.FindType(ExportParameters.Text(parameters, "type")), ExportParameters.Boolean(parameters, "isActive"));
        await foreach (var product in ExportParameters.AllPagesAsync((page, ct) => queries.ListProductsAsync(filter, page, ct), cancellationToken))
        {
            yield return
            [
                product.Sku, product.Name, ProductNames.Of(product.Type), product.BaseUnit, product.TracksLots, product.TracksSerials,
                product.TracksExpiry, product.IsWeighable, ProductNames.Of(product.CostingMethod), product.TaxCategory, product.WithholdingCategory,
                product.IsActive,
            ];
        }
    }
}
