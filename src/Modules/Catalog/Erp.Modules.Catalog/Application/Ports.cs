using System.Data.Common;
using Erp.BuildingBlocks.Errors;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Application;

/// <summary>Escritura en el catálogo del tenant actual. Lo que devuelven las lecturas queda en seguimiento, para cambiarlo.</summary>
internal interface ICatalogStore
{
    void Add(object entity);

    void Remove(object entity);

    uint GetRowVersion(object entity);

    void ExpectRowVersion(object entity, uint rowVersion);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>En una transacción, de una en una por <paramref name="resource"/> dentro del tenant.</summary>
    Task<T> ExecuteExclusivelyAsync<T>(string resource, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);

    /// <summary>La que está en curso, para que otro módulo lea o escriba dentro de ella.</summary>
    DbTransaction CurrentTransaction { get; }

    /// <summary>Espera el turno de otro recurso dentro de la transacción en curso.</summary>
    Task LockAsync(string resource, CancellationToken cancellationToken);
}

internal interface IProductRepository : ICatalogStore
{
    /// <summary>Un producto o una variante del tenant actual.</summary>
    Task<Product?> FindAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>Sin seguimiento: solo para leerlos.</summary>
    Task<IReadOnlyList<Product>> ListAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);

    /// <summary>Id de cada SKU que existe (productos y variantes).</summary>
    Task<IReadOnlyDictionary<string, Guid>> FindIdsBySkuAsync(IReadOnlyCollection<string> skus, CancellationToken cancellationToken);

    /// <summary>Ids de productos activos sin variantes cuyo texto de búsqueda contiene todos los patrones, por nombre.</summary>
    Task<IReadOnlyList<Guid>> SearchIdsAsync(IReadOnlyList<string> patterns, int limit, CancellationToken cancellationToken);

    /// <summary>Cuáles de esos tienen variantes.</summary>
    Task<IReadOnlyCollection<Guid>> ListWithVariantsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, StockTracking>> ReadStockTrackingAsync(
        IReadOnlyCollection<Guid> productIds, DbTransaction transaction, CancellationToken cancellationToken);

    Task<IReadOnlyList<Product>> ListVariantsAsync(Guid parentId, CancellationToken cancellationToken);

    /// <summary>Unidades alternas, por código.</summary>
    /// <param name="productId">El producto principal.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<IReadOnlyList<ProductUnit>> ListUnitsAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>Las de varios productos principales, sin seguimiento.</summary>
    Task<IReadOnlyList<ProductUnit>> ListUnitsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProductBarcode>> ListBarcodesAsync(Guid productId, CancellationToken cancellationToken);

    Task<ProductBarcode?> FindBarcodeAsync(string code, CancellationToken cancellationToken);

    Task<IReadOnlyList<KitComponent>> ListComponentsAsync(Guid kitId, CancellationToken cancellationToken);

    /// <summary>Si algún kit lo lleva.</summary>
    Task<bool> IsComponentAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>Las estándar y las propias, también las inactivas.</summary>
    Task<UnitSet> GetUnitsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<UnitOfMeasure>> ListOwnUnitsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ProductCategory>> ListCategoriesAsync(CancellationToken cancellationToken);
}

internal interface IPriceRepository : ICatalogStore
{
    /// <summary>Por nombre.</summary>
    Task<IReadOnlyList<PriceList>> ListPriceListsAsync(CancellationToken cancellationToken);

    Task<PriceListItem?> FindPriceAsync(Guid priceId, CancellationToken cancellationToken);

    /// <summary>Todo el historial de esos productos en la lista.</summary>
    Task<IReadOnlyList<PriceListItem>> ListPricesAsync(
        Guid priceListId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);
}

internal static class CatalogStoreExtensions
{
    public static async Task<Result<T>> AddAsync<T>(this ICatalogStore store, Result<T> created, CancellationToken cancellationToken)
        where T : class
    {
        if (created.IsSuccess)
        {
            store.Add(created.Value);
            await store.SaveChangesAsync(cancellationToken);
        }

        return created;
    }

    public static async Task<Result<T>> SaveAsync<T>(this ICatalogStore store, T entity, Result changed, CancellationToken cancellationToken)
    {
        if (changed.IsFailure)
        {
            return Result.Failure<T>(changed.Error);
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success(entity);
    }

    /// <summary>Un cambio sin la versión que se leyó es un conflicto: alguien más lo creó o lo cambió antes.</summary>
    public static void Expect(this ICatalogStore store, object entity, uint? rowVersion) =>
        store.ExpectRowVersion(entity, rowVersion ?? throw new DomainException(CommonErrors.ConcurrencyConflict));
}
