using System.Data.Common;
using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Catalog.Application;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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

    public DbTransaction CurrentTransaction => db.Database.CurrentTransaction?.GetDbTransaction()
        ?? throw new InvalidOperationException("No hay una transacción en curso.");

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
        db.ReadInTenantAsync(ct => query.FirstOrDefaultAsync(ct), cancellationToken);

    protected Task<IReadOnlyList<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyList<T>>(async ct => await query.ToListAsync(ct), cancellationToken);
}

internal sealed class ProductRepository(CatalogDbContext db, ITenantContext tenant) : CatalogStore(db), IProductRepository
{
    private readonly RecentReads<Guid, Product> _products = new(db);
    private readonly RecentReads<Guid, UnitSet> _units = new(db);

    private const string TrackingSql =
        """
        SELECT p.id, p.tracks_lots, p.tracks_serials, p.tracks_expiry,
               EXISTS (SELECT 1 FROM catalog.products v WHERE v.tenant_id = p.tenant_id AND v.parent_id = p.id) AS has_variants
          FROM catalog.products p
         WHERE p.tenant_id = @Tenant AND p.id = ANY(@Ids)
        """;

    public Task<Product?> FindAsync(Guid productId, CancellationToken cancellationToken) =>
        FirstOrDefaultAsync(Db.Products.Where(p => p.Id == productId), cancellationToken);

    public async Task<IReadOnlyDictionary<string, Guid>> FindIdsBySkuAsync(IReadOnlyCollection<string> skus, CancellationToken cancellationToken)
    {
        var wanted = skus.Distinct(StringComparer.Ordinal).ToList();
        return wanted.Count == 0
            ? new Dictionary<string, Guid>(StringComparer.Ordinal)
            : await Db.ReadInTenantAsync(
                ct => Db.Products.AsNoTracking().Where(p => wanted.Contains(p.Sku))
                    .ToDictionaryAsync(p => p.Sku, p => p.Id, StringComparer.Ordinal, ct),
                cancellationToken);
    }

    public Task<IReadOnlyList<Product>> ListAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken) =>
        _products.GetManyAsync(
            productIds,
            (missing, ct) =>
            {
                var ids = missing.ToList();
                return ToListAsync(Db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)), ct);
            },
            p => p.Id,
            cancellationToken);

    public async Task<IReadOnlyList<Guid>> SearchIdsAsync(IReadOnlyList<string> patterns, int limit, CancellationToken cancellationToken)
    {
        var query = Db.Products.Where(p => p.IsActive && !Db.Products.Any(v => v.ParentId == p.Id));
        foreach (var pattern in patterns)
        {
            query = query.Where(p => EF.Functions.Like(p.SearchText, CatalogDbContext.Fold(pattern), "\\"));
        }

        return await ToListAsync(query.OrderBy(p => p.Name).ThenBy(p => p.Id).Select(p => p.Id).Take(limit), cancellationToken);
    }

    public async Task<IReadOnlyCollection<Guid>> ListWithVariantsAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var ids = productIds.Select(id => (Guid?)id).ToList();
        return (await ToListAsync(
            Db.Products.Where(p => ids.Contains(p.ParentId)).Select(p => p.ParentId!.Value).Distinct(), cancellationToken)).ToHashSet();
    }

    public async Task<IReadOnlyDictionary<Guid, StockTracking>> ReadStockTrackingAsync(
        IReadOnlyCollection<Guid> productIds, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection ?? throw new InvalidOperationException("La transacción ya terminó.");
        var parameters = new
        {
            Tenant = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto."),
            Ids = productIds.Distinct().ToArray(),
        };
        var found = new Dictionary<Guid, StockTracking>();
        await using var reader = await connection.ExecuteReaderAsync(
            new CommandDefinition(TrackingSql, parameters, transaction, cancellationToken: cancellationToken));
        while (await reader.ReadAsync(cancellationToken))
        {
            found[reader.GetGuid(0)] = new StockTracking(
                reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3), reader.GetBoolean(4));
        }

        return found;
    }

    public Task<IReadOnlyList<Product>> ListVariantsAsync(Guid parentId, CancellationToken cancellationToken) =>
        ToListAsync(Db.Products.Where(p => p.ParentId == parentId).OrderBy(p => p.Id), cancellationToken);

    public Task<IReadOnlyList<ProductUnit>> ListUnitsAsync(Guid productId, CancellationToken cancellationToken) =>
        ToListAsync(Db.ProductUnits.Where(u => u.ProductId == productId).OrderBy(u => u.Unit), cancellationToken);

    public Task<IReadOnlyList<ProductUnit>> ListUnitsAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var ids = productIds.ToList();
        return ToListAsync(Db.ProductUnits.AsNoTracking().Where(u => ids.Contains(u.ProductId)), cancellationToken);
    }

    public Task<IReadOnlyList<ProductBarcode>> ListBarcodesAsync(Guid productId, CancellationToken cancellationToken) =>
        ToListAsync(Db.Barcodes.Where(b => b.ProductId == productId).OrderBy(b => b.Code), cancellationToken);

    public Task<ProductBarcode?> FindBarcodeAsync(string code, CancellationToken cancellationToken) =>
        FirstOrDefaultAsync(Db.Barcodes.Where(b => b.Code == code), cancellationToken);

    public Task<IReadOnlyList<KitComponent>> ListComponentsAsync(Guid kitId, CancellationToken cancellationToken) =>
        ToListAsync(Db.KitComponents.Where(c => c.KitId == kitId).OrderBy(c => c.Id), cancellationToken);

    public Task<bool> IsComponentAsync(Guid productId, CancellationToken cancellationToken) =>
        Db.ReadInTenantAsync(ct => Db.KitComponents.AnyAsync(c => c.ComponentId == productId, ct), cancellationToken);

    public async Task<UnitSet> GetUnitsAsync(CancellationToken cancellationToken) =>
        (await _units.GetAsync(
            Guid.Empty, async ct => new UnitSet((await ListOwnUnitsAsync(ct)).Select(u => u.ToUnit())), cancellationToken))!;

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
