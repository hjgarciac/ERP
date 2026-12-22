namespace Erp.Modules.Catalog.Domain.Prices;

/// <summary>Lo que se va a vender, con la cantidad ya convertida.</summary>
/// <param name="ProductIds">El producto y, si es una variante, después su principal.</param>
/// <param name="Unit">La pedida.</param>
/// <param name="Quantity">En la unidad pedida.</param>
/// <param name="BaseUnit">La base del producto.</param>
/// <param name="BaseQuantity">La misma cantidad, en la base.</param>
/// <param name="Factor">Unidades base que contiene la unidad pedida.</param>
/// <param name="Date">Fecha del documento.</param>
internal sealed record PriceQuery(
    IReadOnlyList<Guid> ProductIds, string Unit, decimal Quantity, string BaseUnit, decimal BaseQuantity, decimal Factor, DateOnly Date);

/// <param name="Item">El precio registrado.</param>
/// <param name="UnitPrice">Por cada unidad pedida.</param>
internal sealed record PriceMatch(PriceListItem Item, decimal UnitPrice);

/// <summary>Elección del precio dentro de una lista.</summary>
internal static class PriceSelection
{
    /// <summary>
    /// De lo más propio a lo más general: la variante antes que su principal y, en cada uno, la unidad pedida antes que la base.
    /// Dentro de eso, la mayor escala vigente que alcanza la cantidad.
    /// </summary>
    public static PriceMatch? Find(IReadOnlyCollection<PriceListItem> items, PriceQuery query)
    {
        foreach (var product in query.ProductIds)
        {
            var own = items.Where(i => i.ProductId == product && i.AppliesOn(query.Date)).ToList();
            if (Best(own, query.Unit, query.Quantity) is { } exact)
            {
                return new PriceMatch(exact, exact.Price);
            }

            if (query.Unit != query.BaseUnit && Best(own, query.BaseUnit, query.BaseQuantity) is { } perBase)
            {
                return new PriceMatch(
                    perBase, decimal.Round(perBase.Price * query.Factor, CatalogNumbers.PriceDecimals, MidpointRounding.AwayFromZero));
            }
        }

        return null;
    }

    private static PriceListItem? Best(IEnumerable<PriceListItem> items, string unit, decimal quantity) =>
        items.Where(i => i.Unit == unit && i.MinQuantity <= quantity).MaxBy(i => i.MinQuantity);
}
