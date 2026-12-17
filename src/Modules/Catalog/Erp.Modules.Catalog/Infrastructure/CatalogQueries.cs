using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Catalog.Application;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Catalog.Infrastructure;

/// <summary>Filtros de la lista de productos.</summary>
/// <param name="Search">Palabras del nombre o el SKU, en cualquier orden, sin importar tildes ni mayúsculas; o un código de barras.</param>
internal sealed record ProductFilter(string? Search, Guid? CategoryId, ProductType? Type, bool? IsActive);

/// <summary>Filtros de los precios.</summary>
/// <param name="ProductId">También los de su producto principal, que le aplican.</param>
/// <param name="On">Solo los que rigen ese día; <c>null</c> = todo el historial.</param>
internal sealed record PriceFilter(Guid? PriceListId, Guid? ProductId, DateOnly? On, string? Search);

/// <summary>Precio con los datos de su producto.</summary>
internal sealed class PriceRow
{
    public Guid Id { get; init; }

    public required PriceListItem Item { get; init; }

    public required string Sku { get; init; }

    public required string ProductName { get; init; }

    public required string Unit { get; init; }

    public decimal MinQuantity { get; init; }

    public DateOnly ValidFrom { get; init; }

    public uint RowVersion { get; init; }
}

/// <summary>Listas y búsquedas.</summary>
internal sealed class CatalogQueries(CatalogDbContext db)
{
    private static readonly Keyset<Product> ByName = Keyset.For<Product>().Ascending(p => p.Name).Unique(p => p.Id);

    private static readonly Keyset<PriceRow> ByProduct = Keyset.For<PriceRow>()
        .Ascending(r => r.ProductName).Ascending(r => r.Sku).Ascending(r => r.Unit).Ascending(r => r.MinQuantity)
        .Descending(r => r.ValidFrom).Unique(r => r.Id);

    /// <summary>Productos y variantes: cada variante queda tras su producto, porque su nombre empieza igual.</summary>
    public Task<CursorPage<Product>> ListProductsAsync(ProductFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var query = Search(db.Products.AsNoTracking(), filter.Search);
        if (filter.CategoryId is { } category)
        {
            query = query.Where(p => p.CategoryId == category);
        }

        if (filter.Type is { } type)
        {
            query = query.Where(p => p.Type == type);
        }

        if (filter.IsActive is { } isActive)
        {
            query = query.Where(p => p.IsActive == isActive);
        }

        return db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(ByName, page, ct), cancellationToken);
    }

    public Task<CursorPage<PriceRow>> ListPricesAsync(PriceFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var items = db.Prices.AsNoTracking();
        if (filter.PriceListId is { } list)
        {
            items = items.Where(i => i.PriceListId == list);
        }

        if (filter.ProductId is { } product)
        {
            items = items.Where(i => i.ProductId == product || db.Products.Any(p => p.Id == product && p.ParentId == i.ProductId));
        }

        if (filter.On is { } date)
        {
            items = items.Where(i => !i.IsVoided && i.ValidFrom <= date && (i.ValidTo == null || i.ValidTo >= date));
        }

        var rows = items.Join(
            Search(db.Products.AsNoTracking(), filter.Search),
            i => i.ProductId,
            p => p.Id,
            (i, p) => new PriceRow
            {
                Id = i.Id,
                Item = i,
                Sku = p.Sku,
                ProductName = p.Name,
                Unit = i.Unit,
                MinQuantity = i.MinQuantity,
                ValidFrom = i.ValidFrom,
                RowVersion = EF.Property<uint>(i, OptimisticConcurrency.VersionProperty),
            });
        return db.ExecuteInTenantTransactionAsync(ct => rows.ToCursorPageAsync(ByProduct, page, ct), cancellationToken);
    }

    /// <summary>Los productos de esos ids: para mostrar sus nombres.</summary>
    public Task<Dictionary<Guid, Product>> FindProductsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.ToList();
        return db.ExecuteInTenantTransactionAsync(
            ct => db.Products.AsNoTracking().Where(p => wanted.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct), cancellationToken);
    }

    private IQueryable<Product> Search(IQueryable<Product> products, string? search)
    {
        var words = SearchTerms.Parse(search);
        if (words.Count == 0)
        {
            return products;
        }

        var code = search!.Trim();
        var byText = products;
        foreach (var pattern in words)
        {
            byText = byText.Where(p => EF.Functions.Like(p.SearchText, CatalogDbContext.Fold(pattern), "\\"));
        }

        return products.Where(p => byText.Any(t => t.Id == p.Id) || db.Barcodes.Any(b => b.ProductId == p.Id && b.Code == code));
    }
}
