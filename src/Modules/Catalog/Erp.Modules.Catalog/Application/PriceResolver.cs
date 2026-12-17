using Erp.Modules.Catalog.Contracts.Prices;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Parties.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Application;

internal sealed class PriceResolver(IPriceRepository prices, IProductRepository products, IPartiesApi parties) : IPriceResolver
{
    public async Task<Result<ResolvedPrice>> ResolveAsync(PriceRequest request, CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0)
        {
            return Result.Failure<ResolvedPrice>(PriceErrors.QuantityRequired);
        }

        if (await products.FindAsync(request.ProductId, cancellationToken) is not { } product)
        {
            return Result.Failure<ResolvedPrice>(ProductErrors.NotFound);
        }

        var units = await products.ReadUnitsAsync(product, cancellationToken);
        if (!units.IsForSale(request.Unit) || units.FactorOf(request.Unit) is not { } factor)
        {
            return Result.Failure<ResolvedPrice>(PriceErrors.UnitNotForSale);
        }

        var baseQuantity = units.ToBase(request.Quantity, request.Unit);
        if (baseQuantity.IsFailure)
        {
            return Result.Failure<ResolvedPrice>(baseQuantity.Error);
        }

        var query = new PriceQuery(
            product.ParentId is { } parent ? [product.Id, parent] : [product.Id],
            request.Unit, request.Quantity, units.Base.Code, baseQuantity.Value, factor, request.Date);
        foreach (var list in await ListsForAsync(request, cancellationToken))
        {
            var items = await prices.ListPricesAsync(list.Id, query.ProductIds, cancellationToken);
            if (PriceSelection.Find(items, query) is { } match)
            {
                return Result.Success(new ResolvedPrice(
                    match.Item.Id, list.Id, list.Name, match.UnitPrice, list.Currency, list.PricesIncludeTax, match.Item.MinQuantity,
                    match.Item.Unit, baseQuantity.Value));
            }
        }

        return Result.Failure<ResolvedPrice>(PriceErrors.PriceNotFound);
    }

    /// <summary>La del tercero y después la predeterminada, si rigen ese día en esa moneda.</summary>
    private async Task<IEnumerable<PriceList>> ListsForAsync(PriceRequest request, CancellationToken cancellationToken)
    {
        var assigned = request.PartyId is { } party ? await parties.GetPriceListIdAsync(party, cancellationToken) : null;
        return (await prices.ListPriceListsAsync(cancellationToken))
            .Where(l => l.Currency == request.Currency && l.AppliesOn(request.Date) && (l.Id == assigned || l.IsDefault))
            .OrderByDescending(l => l.Id == assigned);
    }
}

/// <summary>Las listas que se pueden asignar a un cliente.</summary>
internal sealed class PriceListDirectory(IPriceRepository prices) : IPriceListDirectory
{
    public async Task<IReadOnlyList<PriceListRef>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await prices.ListPriceListsAsync(cancellationToken)).Where(l => l.IsActive).Select(l => new PriceListRef(l.Id, l.Name))];
}
