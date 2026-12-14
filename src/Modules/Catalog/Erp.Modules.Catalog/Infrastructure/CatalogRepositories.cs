using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Catalog.Application;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Catalog.Infrastructure;

internal abstract class CatalogStore(CatalogDbContext db) : ICatalogStore
{
    private static readonly Dictionary<string, Error> Duplicates = new(StringComparer.Ordinal)
    {
        [ProductConfiguration.SkuIndex] = ProductErrors.SkuTaken,
        [ProductConfiguration.VariantIndex] = ProductPartErrors.CombinationTaken,
        [ProductCategoryConfiguration.NameIndex] = ProductPartErrors.CategoryNameTaken,
        [UnitOfMeasureConfiguration.CodeIndex] = UnitErrors.CodeTaken,
        [ProductBarcodeConfiguration.CodeIndex] = ProductPartErrors.BarcodeTaken,
        [PriceListConfiguration.NameIndex] = PriceErrors.ListNameTaken,
    };

    protected CatalogDbContext Db => db;

    public void Add(object entity) => db.Add(entity);

    public void Remove(object entity) => db.Remove(entity);

    public uint GetRowVersion(object entity) => db.GetVersion(entity);

    public void ExpectRowVersion(object entity, uint rowVersion) => db.ExpectVersion(entity, rowVersion);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: { } index,
        } && Duplicates.ContainsKey(index))
        {
            throw new DomainException(Duplicates[index]);
        }
    }

    public Task<T> ExecuteExclusivelyAsync<T>(string resource, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                await LockAsync(resource, ct);
                return await work(ct);
            },
            cancellationToken);

    public Task LockAsync(string resource, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended('catalog:' || current_setting('app.tenant_id') || ':' || {resource}, 0))",
            cancellationToken);

    protected Task<T?> FirstOrDefaultAsync<T>(IQueryable<T> query, CancellationToken cancellationToken)
        where T : class =>
        db.ExecuteInTenantTransactionAsync(ct => query.FirstOrDefaultAsync(ct), cancellationToken);

    protected Task<IReadOnlyList<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<T>>(async ct => await query.ToListAsync(ct), cancellationToken);
}

internal sealed class ProductRepository(CatalogDbContext db) : CatalogStore(db), IProductRepository
{
    public Task<Product?> FindAsync(Guid productId, CancellationToken cancellationToken) =>
        FirstOrDefaultAsync(Db.Products.Where(p => p.Id == productId), cancellationToken);

    public Task<IReadOnlyList<Product>> ListVariantsAsync(Guid parentId, CancellationToken cancellationToken) =>
        ToListAsync(Db.Products.Where(p => p.ParentId == parentId).OrderBy(p => p.Id), cancellationToken);

    public Task<IReadOnlyList<ProductUnit>> ListUnitsAsync(Guid productId, CancellationToken cancellationToken) =>
        ToListAsync(Db.ProductUnits.Where(u => u.ProductId == productId).OrderBy(u => u.Unit), cancellationToken);

    public Task<IReadOnlyList<ProductBarcode>> ListBarcodesAsync(Guid productId, CancellationToken cancellationToken) =>
        ToListAsync(Db.Barcodes.Where(b => b.ProductId == productId).OrderBy(b => b.Code), cancellationToken);

    public Task<ProductBarcode?> FindBarcodeAsync(string code, CancellationToken cancellationToken) =>
        FirstOrDefaultAsync(Db.Barcodes.Where(b => b.Code == code), cancellationToken);

    public Task<IReadOnlyList<KitComponent>> ListComponentsAsync(Guid kitId, CancellationToken cancellationToken) =>
        ToListAsync(Db.KitComponents.Where(c => c.KitId == kitId).OrderBy(c => c.Id), cancellationToken);

    public Task<bool> IsComponentAsync(Guid productId, CancellationToken cancellationToken) =>
        Db.ExecuteInTenantTransactionAsync(ct => Db.KitComponents.AnyAsync(c => c.ComponentId == productId, ct), cancellationToken);

    public async Task<UnitSet> GetUnitsAsync(CancellationToken cancellationToken) =>
        new((await ListOwnUnitsAsync(cancellationToken)).Select(u => u.ToUnit()));

    public Task<IReadOnlyList<UnitOfMeasure>> ListOwnUnitsAsync(CancellationToken cancellationToken) =>
        ToListAsync(Db.Units.OrderBy(u => u.Name), cancellationToken);

    public Task<IReadOnlyList<ProductCategory>> ListCategoriesAsync(CancellationToken cancellationToken) =>
        ToListAsync(Db.Categories.OrderBy(c => c.Name), cancellationToken);
}

internal sealed class PriceRepository(CatalogDbContext db) : CatalogStore(db), IPriceRepository
{
    public Task<IReadOnlyList<PriceList>> ListPriceListsAsync(CancellationToken cancellationToken) =>
        ToListAsync(Db.PriceLists.OrderBy(l => l.Name), cancellationToken);

    public Task<PriceListItem?> FindPriceAsync(Guid priceId, CancellationToken cancellationToken) =>
        FirstOrDefaultAsync(Db.Prices.Where(i => i.Id == priceId), cancellationToken);

    public Task<IReadOnlyList<PriceListItem>> ListPricesAsync(
        Guid priceListId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var ids = productIds.ToList();
        return ToListAsync(Db.Prices.Where(i => i.PriceListId == priceListId && ids.Contains(i.ProductId)), cancellationToken);
    }
}
