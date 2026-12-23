using Erp.BuildingBlocks.DataTransfer;
using Erp.Modules.Catalog.Application;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Infrastructure;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Infrastructure.DataTransfer;

/// <summary>Importación de productos. Cada fila pasa por <see cref="ProductAdministration.CreateAsync"/>.</summary>
internal sealed class ProductImport(CatalogDbContext db, IProductRepository products, ProductAdministration administration) : IImportHandler
{
    public static readonly ImportDefinition Definition = new(
        "catalog.products",
        CatalogPermissions.ProductsWrite,
        [
            ImportField.Text("sku", ProductErrors.SkuMaxLength, required: true) with { Example = "P-0001" },
            ImportField.Text("name", ProductErrors.NameMaxLength, required: true),
            ImportField.Choice("type", ["stockable", "service", "kit"]) with { Example = "stockable" },
            ImportField.Text("base_unit", 20, required: true) with { Example = "unit" },
            ImportField.Text("category", ProductCategory.NameMaxLength),
            ImportField.Boolean("tracks_lots"),
            ImportField.Boolean("tracks_serials"),
            ImportField.Boolean("tracks_expiry"),
            ImportField.Boolean("is_weighable"),
            ImportField.Choice("costing_method", ["average", "fifo"]) with { Example = "average" },
            ImportField.Text("tax_category", 50),
            ImportField.Text("withholding_category", 50),
            ImportField.Boolean("is_active"),
        ])
    {
        KeyFields = ["sku"],
    };

    public Task ValidateAsync(ImportBatch batch, CancellationToken cancellationToken) =>
        batch.IsApplying ? Task.CompletedTask : RunAsync(batch, null, cancellationToken);

    public Task ApplyAsync(ImportBatch batch, IImportCommit commit, CancellationToken cancellationToken) =>
        RunAsync(batch, commit, cancellationToken);

    private static string? FieldOf(Error error) => error.Code switch
    {
        "catalog.product.sku_required" or "catalog.product.sku_too_long" or "catalog.product.sku_taken" => "sku",
        "catalog.product.name_required" or "catalog.product.name_too_long" => "name",
        "catalog.uom.unknown" => "base_unit",
        "catalog.product.category_not_found" => "category",
        "catalog.product.tax_category_unknown" => "tax_category",
        "catalog.product.withholding_category_unknown" => "withholding_category",
        "catalog.product.costing_not_available" => "costing_method",
        "catalog.product.expiry_needs_lots" => "tracks_expiry",
        "catalog.product.serials_need_whole_units" => "tracks_serials",
        "catalog.product.weighable_needs_weight" => "is_weighable",
        "catalog.product.tracking_not_allowed" => "type",
        _ => null,
    };

    private async Task RunAsync(ImportBatch batch, IImportCommit? commit, CancellationToken cancellationToken)
    {
        var categories = (await products.ListCategoriesAsync(cancellationToken))
            .GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        await ImportExecution.RunAsync(
            db,
            batch,
            commit,
            async (row, ct) =>
            {
                Guid? categoryId = null;
                if (row.Text("category") is { } category)
                {
                    if (!categories.TryGetValue(category.Trim(), out var found))
                    {
                        return Result.Failure(ProductErrors.CategoryNotFound);
                    }

                    categoryId = found;
                }

                var type = row.Text("type") switch
                {
                    "service" => ProductType.Service,
                    "kit" => ProductType.Kit,
                    _ => ProductType.Stockable,
                };
                var data = new ProductData(
                    row.Text("sku"),
                    row.Text("name"),
                    categoryId,
                    row.Boolean("tracks_lots") ?? false,
                    row.Boolean("tracks_serials") ?? false,
                    row.Boolean("tracks_expiry") ?? false,
                    row.Boolean("is_weighable") ?? false,
                    row.Text("costing_method") == "fifo" ? CostingMethod.Fifo : CostingMethod.Average,
                    row.Text("tax_category"),
                    row.Boolean("is_active") ?? true,
                    row.Text("withholding_category"));
                return await administration.CreateAsync(type, row.Text("base_unit"), data, ct);
            },
            FieldOf,
            cancellationToken);
    }
}

/// <summary>Importación de unidades alternas (una caja de 12...). Agrega o cambia con <see cref="ProductAdministration.SaveUnitAsync"/>.</summary>
internal sealed class ProductUnitImport(CatalogDbContext db, IProductRepository products, ProductAdministration administration) : IImportHandler
{
    public static readonly ImportDefinition Definition = new(
        "catalog.product_units",
        CatalogPermissions.ProductsWrite,
        [
            ImportField.Text("sku", ProductErrors.SkuMaxLength, required: true) with { Example = "P-0001" },
            ImportField.Text("unit", 20, required: true) with { Example = "box12" },
            ImportField.Number("factor", 10, minimum: 0) with { Example = "12" },
            ImportField.Boolean("for_purchase"),
            ImportField.Boolean("for_sale"),
            ImportField.Boolean("for_stock"),
            ImportField.Boolean("is_active"),
        ])
    {
        KeyFields = ["sku", "unit"],
    };

    public Task ValidateAsync(ImportBatch batch, CancellationToken cancellationToken) =>
        batch.IsApplying ? Task.CompletedTask : RunAsync(batch, null, cancellationToken);

    public Task ApplyAsync(ImportBatch batch, IImportCommit commit, CancellationToken cancellationToken) =>
        RunAsync(batch, commit, cancellationToken);

    private static string? FieldOf(Error error) => error.Code switch
    {
        "catalog.product.not_found" => "sku",
        "catalog.uom.unknown" or "catalog.product_uom.is_base" => "unit",
        "catalog.product_uom.factor_required" or "catalog.product_uom.factor_fixed" or "catalog.product_uom.factor_loses_precision" => "factor",
        "catalog.product_uom.use_required" => "for_sale",
        _ => null,
    };

    private async Task RunAsync(ImportBatch batch, IImportCommit? commit, CancellationToken cancellationToken)
    {
        var ids = await products.FindIdsBySkuAsync([.. batch.ValidRows.Select(r => r.Text("sku")!)], cancellationToken);
        await ImportExecution.RunAsync(
            db,
            batch,
            commit,
            async (row, ct) =>
            {
                if (!ids.TryGetValue(row.Text("sku")!, out var productId))
                {
                    return Result.Failure(ProductErrors.NotFound);
                }

                var unit = row.Text("unit")!;
                var existing = (await products.ListUnitsAsync(productId, ct)).FirstOrDefault(u => u.Unit == unit);
                var data = new ProductUnitData(
                    row.DecimalValue("factor"),
                    row.Boolean("for_purchase") ?? existing?.ForPurchase ?? true,
                    row.Boolean("for_sale") ?? existing?.ForSale ?? true,
                    row.Boolean("for_stock") ?? existing?.ForStock ?? false,
                    row.Boolean("is_active") ?? true);
                var version = existing is null ? (uint?)null : products.GetRowVersion(existing);
                return await administration.SaveUnitAsync(productId, unit, data, version, ct);
            },
            FieldOf,
            cancellationToken);
    }
}

/// <summary>Importación de precios de listas. Cada fila registra un precio con <see cref="PriceAdministration.RegisterAsync"/>.</summary>
internal sealed class PriceListItemImport(
    CatalogDbContext db, IProductRepository products, IPriceRepository prices, PriceAdministration administration) : IImportHandler
{
    public static readonly ImportDefinition Definition = new(
        "catalog.price_list_items",
        CatalogPermissions.PricesWrite,
        [
            ImportField.Text("price_list", PriceList.NameMaxLength, required: true),
            ImportField.Text("sku", ProductErrors.SkuMaxLength, required: true) with { Example = "P-0001" },
            ImportField.Text("unit", 20, required: true) with { Example = "unit" },
            ImportField.Number("min_quantity", 6, minimum: 0) with { Example = "0" },
            ImportField.Number("price", 8, required: true, minimum: 0) with { Example = "12500" },
            ImportField.Date("valid_from", required: true) with { Example = "2027-01-01" },
            ImportField.Date("valid_to"),
        ])
    {
        KeyFields = ["price_list", "sku", "unit", "min_quantity", "valid_from"],
    };

    public Task ValidateAsync(ImportBatch batch, CancellationToken cancellationToken) =>
        batch.IsApplying ? Task.CompletedTask : RunAsync(batch, null, cancellationToken);

    public Task ApplyAsync(ImportBatch batch, IImportCommit commit, CancellationToken cancellationToken) =>
        RunAsync(batch, commit, cancellationToken);

    private static string? FieldOf(Error error) => error.Code switch
    {
        "catalog.price_list.not_found" => "price_list",
        "catalog.product.not_found" => "sku",
        "catalog.price.unit_not_for_sale" => "unit",
        "catalog.price.min_quantity_invalid" => "min_quantity",
        "catalog.price.invalid" => "price",
        "catalog.price.validity_invalid" or "catalog.price.validity_overlap" => "valid_from",
        _ => null,
    };

    private async Task RunAsync(ImportBatch batch, IImportCommit? commit, CancellationToken cancellationToken)
    {
        var lists = (await prices.ListPriceListsAsync(cancellationToken))
            .GroupBy(l => l.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        var ids = await products.FindIdsBySkuAsync([.. batch.ValidRows.Select(r => r.Text("sku")!)], cancellationToken);
        await ImportExecution.RunAsync(
            db,
            batch,
            commit,
            async (row, ct) =>
            {
                if (!lists.TryGetValue(row.Text("price_list")!.Trim(), out var listId))
                {
                    return Result.Failure(PriceErrors.ListNotFound);
                }

                if (!ids.TryGetValue(row.Text("sku")!, out var productId))
                {
                    return Result.Failure(ProductErrors.NotFound);
                }

                var data = new PriceData(
                    listId, productId, row.Text("unit")!, row.DecimalValue("min_quantity") ?? 0, row.DecimalValue("price")!.Value,
                    row.Date("valid_from")!.Value, row.Date("valid_to"));
                return await administration.RegisterAsync(data, ct);
            },
            FieldOf,
            cancellationToken);
    }
}
