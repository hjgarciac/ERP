using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Currencies.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Application;

/// <summary>Listas de precios y sus precios. Nada se borra.</summary>
internal sealed class PriceAdministration(IPriceRepository prices, IProductRepository products, ICurrenciesApi currencies)
{
    /// <summary>Todas las listas a la vez: solo una puede ser la predeterminada de su moneda.</summary>
    private const string ListsLock = "price-lists";

    public async Task<Result<PriceList>> CreateListAsync(string? currency, PriceListData data, CancellationToken cancellationToken)
    {
        if ((await currencies.ListEnabledAsync(cancellationToken)).FirstOrDefault(c => c.Code == currency) is not { } enabled)
        {
            return Result.Failure<PriceList>(PriceErrors.CurrencyNotEnabled);
        }

        var created = PriceList.Create(enabled.Code, data);
        return created.IsFailure
            ? created
            : await prices.ExecuteExclusivelyAsync(
                ListsLock,
                async ct =>
                {
                    await DemoteOthersAsync(created.Value, data, ct);
                    return await prices.AddAsync(created, ct);
                },
                cancellationToken);
    }

    public Task<Result<PriceList>> UpdateListAsync(Guid id, PriceListData data, uint? rowVersion, CancellationToken cancellationToken) =>
        prices.ExecuteExclusivelyAsync(
            ListsLock,
            async ct =>
            {
                if ((await prices.ListPriceListsAsync(ct)).FirstOrDefault(l => l.Id == id) is not { } list)
                {
                    return Result.Failure<PriceList>(PriceErrors.ListNotFound);
                }

                // Se comprueba antes de quitarle a la otra ser la predeterminada: eso ya queda guardado.
                var valid = PriceList.Create(list.Currency, data);
                if (valid.IsFailure)
                {
                    return valid;
                }

                await DemoteOthersAsync(list, data, ct);
                prices.Expect(list, rowVersion);
                return await prices.SaveAsync(list, list.Change(data), ct);
            },
            cancellationToken);

    public async Task<Result<PriceListItem>> RegisterAsync(PriceData data, CancellationToken cancellationToken)
    {
        if ((await prices.ListPriceListsAsync(cancellationToken)).All(l => l.Id != data.PriceListId))
        {
            return Result.Failure<PriceListItem>(PriceErrors.ListNotFound);
        }

        if (await products.FindAsync(data.ProductId, cancellationToken) is not { } product)
        {
            return Result.Failure<PriceListItem>(ProductErrors.NotFound);
        }

        if (!(await products.ReadUnitsAsync(product, cancellationToken)).IsForSale(data.Unit))
        {
            return Result.Failure<PriceListItem>(PriceErrors.UnitNotForSale);
        }

        return await prices.ExecuteExclusivelyAsync(
            LockOf(data.PriceListId, data.ProductId),
            async ct => await prices.AddAsync(
                PriceListItem.Register(await prices.ListPricesAsync(data.PriceListId, [data.ProductId], ct), data), ct),
            cancellationToken);
    }

    public Task<Result<PriceListItem>> EndAsync(Guid priceId, DateOnly? validTo, uint? rowVersion, CancellationToken cancellationToken) =>
        ChangeAsync(
            priceId,
            (price, history) =>
            {
                prices.Expect(price, rowVersion);
                return price.End(history, validTo);
            },
            cancellationToken);

    public Task<Result<PriceListItem>> VoidAsync(Guid priceId, CancellationToken cancellationToken) =>
        ChangeAsync(
            priceId,
            (price, _) =>
            {
                price.Void();
                return Result.Success();
            },
            cancellationToken);

    private static string LockOf(Guid priceListId, Guid productId) => $"prices:{priceListId}:{productId}";

    private async Task<Result<PriceListItem>> ChangeAsync(
        Guid priceId, Func<PriceListItem, IReadOnlyList<PriceListItem>, Result> change, CancellationToken cancellationToken)
    {
        if (await prices.FindPriceAsync(priceId, cancellationToken) is not { } price)
        {
            return Result.Failure<PriceListItem>(PriceErrors.LineNotFound);
        }

        return await prices.ExecuteExclusivelyAsync(
            LockOf(price.PriceListId, price.ProductId),
            async ct => await prices.SaveAsync(
                price, change(price, await prices.ListPricesAsync(price.PriceListId, [price.ProductId], ct)), ct),
            cancellationToken);
    }

    /// <summary>Guarda ya el cambio de la anterior: el índice único no admite dos ni por un momento.</summary>
    private async Task DemoteOthersAsync(PriceList list, PriceListData data, CancellationToken cancellationToken)
    {
        if (data.IsDefault &&
            (await prices.ListPriceListsAsync(cancellationToken))
                .FirstOrDefault(l => l.Id != list.Id && l.IsDefault && l.Currency == list.Currency) is { } previous)
        {
            previous.Demote();
            await prices.SaveChangesAsync(cancellationToken);
        }
    }
}
