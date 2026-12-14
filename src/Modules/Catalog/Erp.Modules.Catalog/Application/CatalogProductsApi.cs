using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain;
using Erp.Modules.Catalog.Domain.Products;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Application;

internal sealed class CatalogProductsApi(IProductRepository repository) : ICatalogProductsApi
{
    public async Task<ProductDto?> FindAsync(Guid productId, CancellationToken cancellationToken)
    {
        if (await repository.FindAsync(productId, cancellationToken) is not { } product)
        {
            return null;
        }

        var parent = product.ParentId is { } parentId ? await repository.FindAsync(parentId, cancellationToken) : null;
        var hasVariants = product.ParentId is null && (await repository.ListVariantsAsync(productId, cancellationToken)).Count > 0;
        return new ProductDto(
            product.Id, product.Sku, product.Name, product.ParentId, hasVariants, product.Type, product.BaseUnit, product.TracksLots,
            product.TracksSerials, product.TracksExpiry, product.IsWeighable, product.CostingMethod, product.TaxCategory,
            product.IsActive && parent is not { IsActive: false });
    }

    public async Task<BarcodeMatch?> FindByBarcodeAsync(string code, CancellationToken cancellationToken) =>
        CatalogText.EmptyToNull(code) is { } text && await repository.FindBarcodeAsync(text, cancellationToken) is { } barcode
            ? new BarcodeMatch(barcode.ProductId, barcode.Unit)
            : null;

    public async Task<Result<decimal>> ToBaseQuantityAsync(
        Guid productId, decimal quantity, string unit, CancellationToken cancellationToken) =>
        await repository.FindAsync(productId, cancellationToken) is { } product
            ? (await repository.ReadUnitsAsync(product, cancellationToken)).ToBase(quantity, unit)
            : Result.Failure<decimal>(ProductErrors.NotFound);
}
