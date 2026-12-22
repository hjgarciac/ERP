using System.Data.Common;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain;
using Erp.Modules.Catalog.Domain.Products;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Application;

internal sealed class CatalogProductsApi(IProductRepository repository) : ICatalogProductsApi
{
    public async Task<ProductDto?> FindAsync(Guid productId, CancellationToken cancellationToken) =>
        (await FindManyAsync([productId], cancellationToken)).GetValueOrDefault(productId);

    public Task<IReadOnlyDictionary<string, Guid>> FindIdsBySkuAsync(IReadOnlyCollection<string> skus, CancellationToken cancellationToken) =>
        repository.FindIdsBySkuAsync(skus, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, ProductDto>> FindManyAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var products = await repository.ListAsync([.. productIds.Distinct()], cancellationToken);
        if (products.Count == 0)
        {
            return new Dictionary<Guid, ProductDto>();
        }

        var parents = products.Where(p => p.ParentId is not null).Select(p => p.ParentId!.Value).Distinct().ToList();
        var inactive = parents.Count == 0
            ? []
            : (await repository.ListAsync(parents, cancellationToken)).Where(p => !p.IsActive).Select(p => p.Id).ToHashSet();
        var withVariants = await repository.ListWithVariantsAsync(
            [.. products.Where(p => p.ParentId is null).Select(p => p.Id)], cancellationToken);
        return products.ToDictionary(
            p => p.Id,
            p => new ProductDto(
                p.Id, p.Sku, p.Name, p.ParentId, withVariants.Contains(p.Id), p.Type, p.BaseUnit, p.TracksLots, p.TracksSerials,
                p.TracksExpiry, p.IsWeighable, p.CostingMethod, p.TaxCategory,
                p.IsActive && !(p.ParentId is { } parent && inactive.Contains(parent)), p.CategoryId, p.WithholdingCategory));
    }

    public async Task<IReadOnlyList<ProductDto>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        var patterns = SearchTerms.Parse(text);
        if (patterns.Count == 0 || text.Length > SearchTerms.MaxLength)
        {
            return [];
        }

        var ids = await repository.SearchIdsAsync(patterns, Math.Clamp(limit, 1, 50), cancellationToken);
        var found = await FindManyAsync(ids, cancellationToken);
        return [.. ids.Where(found.ContainsKey).Select(id => found[id]).Where(p => p.IsActive)];
    }

    public async Task<BarcodeMatch?> FindByBarcodeAsync(string code, CancellationToken cancellationToken) =>
        CatalogText.EmptyToNull(code) is { } text && await repository.FindBarcodeAsync(text, cancellationToken) is { } barcode
            ? new BarcodeMatch(barcode.ProductId, barcode.Unit)
            : null;

    public async Task<Result<decimal>> ToBaseQuantityAsync(
        Guid productId, decimal quantity, string unit, CancellationToken cancellationToken) =>
        (await ToBaseQuantitiesAsync([new ProductQuantity(productId, quantity, unit)], cancellationToken))[0];

    public async Task<IReadOnlyList<Result<decimal>>> ToBaseQuantitiesAsync(
        IReadOnlyList<ProductQuantity> quantities, CancellationToken cancellationToken)
    {
        var products = (await repository.ListAsync([.. quantities.Select(q => q.ProductId).Distinct()], cancellationToken))
            .ToDictionary(p => p.Id);
        if (products.Count == 0)
        {
            return [.. quantities.Select(_ => Result.Failure<decimal>(ProductErrors.NotFound))];
        }

        var units = await repository.GetUnitsAsync(cancellationToken);
        var alternates = (await repository.ListUnitsAsync([.. products.Values.Select(p => p.FamilyId).Distinct()], cancellationToken))
            .ToLookup(u => u.ProductId);
        return
        [
            .. quantities.Select(q => products.TryGetValue(q.ProductId, out var product)
                ? new ProductUnits(units.Get(product.BaseUnit), [.. alternates[product.FamilyId]]).ToBase(q.Quantity, q.Unit)
                : Result.Failure<decimal>(ProductErrors.NotFound)),
        ];
    }

    public async Task<IReadOnlyList<KitComponentDto>> GetKitComponentsAsync(Guid kitId, CancellationToken cancellationToken)
    {
        var components = await repository.ListComponentsAsync(kitId, cancellationToken);
        if (components.Count == 0)
        {
            return [];
        }

        var bases = await ToBaseQuantitiesAsync(
            [.. components.Select(c => new ProductQuantity(c.ComponentId, c.Quantity, c.Unit))], cancellationToken);

        // Lo guardado ya se validó al agregar el componente: su conversión no falla.
        return [.. components.Select((c, i) => new KitComponentDto(c.ComponentId, c.Quantity, c.Unit, bases[i].Value))];
    }

    public Task<IReadOnlyDictionary<Guid, StockTracking>> ReadStockTrackingAsync(
        IReadOnlyCollection<Guid> productIds, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return repository.ReadStockTrackingAsync(productIds, transaction, cancellationToken);
    }
}
