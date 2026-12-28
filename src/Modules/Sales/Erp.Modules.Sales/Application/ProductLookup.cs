using Erp.BuildingBlocks.Parameters;
using Erp.Modules.Catalog.Contracts.Prices;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Producto encontrado para vender, con su precio de lista y lo disponible.</summary>
/// <param name="Unit">La del código de barras leído o la unidad base.</param>
/// <param name="UnitPrice">En <see cref="PriceCurrency"/>; <c>null</c> si no tiene precio vigente.</param>
/// <param name="Available">En unidad base, en el almacén pedido (o en todos); <c>null</c> si no maneja existencias.</param>
internal sealed record ProductHit(
    ProductDto Product, string Unit, decimal? UnitPrice, string PriceCurrency, bool PriceIncludesTax, decimal? Available, bool ByBarcode);

/// <summary>
/// Búsqueda de la pantalla de factura rápida: primero el código de barras exacto (lo que da el lector) y, si no, el SKU o el
/// nombre. Precio con la lista del cliente en la moneda en que se fijan los precios (la de referencia, si la sucursal la usa).
/// </summary>
internal sealed class ProductLookup(
    ICatalogProductsApi catalog, IPriceResolver prices, IInventoryApi inventory, IOrganizationDirectory organization, IParameters parameters)
{
    public const int Limit = 20;

    public async Task<Result<IReadOnlyList<ProductHit>>> FindAsync(
        string text, Guid branchId, Guid? partyId, Guid? warehouseId, CancellationToken cancellationToken)
    {
        var branch = await organization.FindBranchAsync(branchId, cancellationToken);
        if (branch is not { IsActive: true })
        {
            return Result.Failure<IReadOnlyList<ProductHit>>(SalesErrors.BranchNotFound);
        }

        var code = text.Trim();
        List<(ProductDto Product, string Unit, bool ByBarcode)> found = [];
        if (await catalog.FindByBarcodeAsync(code, cancellationToken) is { } match &&
            await catalog.FindAsync(match.ProductId, cancellationToken) is { IsActive: true, HasVariants: false } scanned)
        {
            found.Add((scanned, match.Unit, true));
        }
        else
        {
            found.AddRange((await catalog.SearchAsync(code, Limit, cancellationToken)).Select(p => (p, p.BaseUnit, false)));
        }

        var reference = await parameters.GetAsync(
            SalesParameters.ReferenceCurrency, ParameterScope.Branch(branch.CompanyId, branch.Id), cancellationToken);
        var currency = string.IsNullOrEmpty(reference) ? branch.CompanyBaseCurrency : reference;
        var stockable = found.Where(f => f.Product.Type == ProductType.Stockable).Select(f => f.Product.Id).ToList();
        var availability = stockable.Count == 0 ? [] : await inventory.GetAvailabilityAsync(stockable, cancellationToken);

        var listed = await prices.ResolveManyAsync(
            [.. found.Select(f => new PriceRequest(f.Product.Id, f.Unit, 1m, currency, branch.Today, partyId))], cancellationToken);
        var hits = new List<ProductHit>(found.Count);
        foreach (var ((product, unit, byBarcode), price) in found.Zip(listed))
        {
            decimal? available = product.Type == ProductType.Stockable
                ? availability.Where(a => a.ProductId == product.Id && (warehouseId is null || a.WarehouseId == warehouseId)).Sum(a => a.Available)
                : null;
            hits.Add(new ProductHit(
                product, unit, price.IsSuccess ? price.Value.UnitPrice : null, currency, price.IsSuccess && price.Value.IncludesTax, available, byBarcode));
        }

        return Result.Success<IReadOnlyList<ProductHit>>(hits);
    }
}
