using Erp.Modules.Catalog.Contracts.Prices;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Parties.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Application;

internal sealed class PriceResolver(IPriceRepository prices, IProductRepository products, IPartiesApi parties) : IPriceResolver
{
    public async Task<Result<ResolvedPrice>> ResolveAsync(PriceRequest request, CancellationToken cancellationToken) =>
        (await ResolveManyAsync([request], cancellationToken))[0];

    public async Task<IReadOnlyList<Result<ResolvedPrice>>> ResolveManyAsync(
        IReadOnlyList<PriceRequest> requests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var results = new Result<ResolvedPrice>[requests.Count];
        var searches = await PrepareAsync(requests, results, cancellationToken);
        if (searches.Count == 0)
        {
            return results;
        }

        await FindListsAsync(searches, cancellationToken);

        // Primero la lista del tercero para todos; los que no estén en ella, en la predeterminada.
        for (var turn = 0; searches.Count > 0; turn++)
        {
            foreach (var search in searches.Where(s => s.Lists.Count <= turn))
            {
                results[search.Index] = Result.Failure<ResolvedPrice>(PriceErrors.PriceNotFound);
            }

            searches.RemoveAll(s => s.Lists.Count <= turn);
            foreach (var group in searches.GroupBy(s => s.Lists[turn].Id).ToList())
            {
                var items = (await prices.ListPricesAsync(
                    group.Key, [.. group.SelectMany(s => s.Query.ProductIds).Distinct()], cancellationToken)).ToLookup(i => i.ProductId);
                var matches = group
                    .Select(s => (Search: s, Match: PriceSelection.Find([.. s.Query.ProductIds.SelectMany(id => items[id])], s.Query)))
                    .Where(f => f.Match is not null);
                foreach (var (search, match) in matches)
                {
                    var list = search.Lists[turn];
                    results[search.Index] = Result.Success(new ResolvedPrice(
                        match!.Item.Id, list.Id, list.Name, match.UnitPrice, list.Currency, list.PricesIncludeTax, match.Item.MinQuantity,
                        match.Item.Unit, search.Query.BaseQuantity));
                    searches.Remove(search);
                }
            }
        }

        return results;
    }

    /// <summary>Producto y unidades de cada pedido. Los que ya fallan quedan resueltos.</summary>
    private async Task<List<Search>> PrepareAsync(
        IReadOnlyList<PriceRequest> requests, Result<ResolvedPrice>[] results, CancellationToken cancellationToken)
    {
        var found = (await products.ListAsync(
            [.. requests.Where(r => r.Quantity > 0).Select(r => r.ProductId).Distinct()], cancellationToken)).ToDictionary(p => p.Id);
        var units = found.Count == 0 ? null : await products.GetUnitsAsync(cancellationToken);
        var alternates = (found.Count == 0
            ? []
            : await products.ListUnitsAsync([.. found.Values.Select(p => p.FamilyId).Distinct()], cancellationToken)).ToLookup(u => u.ProductId);

        var searches = new List<Search>(requests.Count);
        for (var i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            if (request.Quantity <= 0)
            {
                results[i] = Result.Failure<ResolvedPrice>(PriceErrors.QuantityRequired);
                continue;
            }

            if (!found.TryGetValue(request.ProductId, out var product))
            {
                results[i] = Result.Failure<ResolvedPrice>(ProductErrors.NotFound);
                continue;
            }

            var own = new ProductUnits(units!.Get(product.BaseUnit), [.. alternates[product.FamilyId]]);
            if (!own.IsForSale(request.Unit) || own.FactorOf(request.Unit) is not { } factor)
            {
                results[i] = Result.Failure<ResolvedPrice>(PriceErrors.UnitNotForSale);
                continue;
            }

            var baseQuantity = own.ToBase(request.Quantity, request.Unit);
            if (baseQuantity.IsFailure)
            {
                results[i] = Result.Failure<ResolvedPrice>(baseQuantity.Error);
                continue;
            }

            searches.Add(new Search(i, request, new PriceQuery(
                product.ParentId is { } parent ? [product.Id, parent] : [product.Id],
                request.Unit, request.Quantity, own.Base.Code, baseQuantity.Value, factor, request.Date)));
        }

        return searches;
    }

    /// <summary>Para cada pedido, la lista del tercero y después la predeterminada, si rigen ese día en esa moneda.</summary>
    private async Task FindListsAsync(List<Search> searches, CancellationToken cancellationToken)
    {
        var assigned = new Dictionary<Guid, Guid?>();
        foreach (var party in searches.Select(s => s.Request.PartyId).OfType<Guid>().Distinct())
        {
            assigned[party] = await parties.GetPriceListIdAsync(party, cancellationToken);
        }

        var lists = await prices.ListPriceListsAsync(cancellationToken);
        foreach (var search in searches)
        {
            var own = search.Request.PartyId is { } party ? assigned[party] : null;
            search.Lists =
            [
                .. lists.Where(l => l.Currency == search.Request.Currency && l.AppliesOn(search.Request.Date) && (l.Id == own || l.IsDefault))
                    .OrderByDescending(l => l.Id == own),
            ];
        }
    }

    private sealed class Search(int index, PriceRequest request, PriceQuery query)
    {
        public int Index => index;

        public PriceRequest Request => request;

        public PriceQuery Query => query;

        public IReadOnlyList<PriceList> Lists { get; set; } = [];
    }
}

/// <summary>Las listas que se pueden asignar a un cliente.</summary>
internal sealed class PriceListDirectory(IPriceRepository prices) : IPriceListDirectory
{
    public async Task<IReadOnlyList<PriceListRef>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await prices.ListPriceListsAsync(cancellationToken)).Where(l => l.IsActive).Select(l => new PriceListRef(l.Id, l.Name))];
}
