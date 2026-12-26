using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>Mínimo y máximo con los nombres que se muestran.</summary>
internal sealed record StockLevelView(StockLevel Level, ProductDto Product, WarehouseDto Warehouse, uint RowVersion);

/// <summary>Mínimos y máximos por producto y almacén, en los almacenes que el usuario alcanza.</summary>
internal sealed class StockLevels(
    InventoryDbContext db, IAccessControl access, ICatalogProductsApi catalog, IOrganizationDirectory organization)
{
    private static readonly Keyset<StockLevel> ByProduct =
        Keyset.For<StockLevel>().Ascending(l => l.ProductId).Unique(l => l.WarehouseId);

    public async Task<CursorPage<StockLevelView>> ListAsync(
        Guid? productId, Guid? warehouseId, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(InventoryPermissions.StockRead, DataScopeKind.Warehouse, cancellationToken);

        // Con seguimiento: la versión (xmin) es una propiedad sombra y sin él saldría con 0.
        var query = db.StockLevels.WhereInScope(allowed, l => l.WarehouseId);
        query = productId is null ? query : query.Where(l => l.ProductId == productId);
        query = warehouseId is null ? query : query.Where(l => l.WarehouseId == warehouseId);
        var found = await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(ByProduct, page, ct), cancellationToken);
        var products = await catalog.FindManyAsync([.. found.Items.Select(l => l.ProductId).Distinct()], cancellationToken);
        var warehouses = await organization.FindWarehousesAsync([.. found.Items.Select(l => l.WarehouseId).Distinct()], cancellationToken);
        return found.Map(l => new StockLevelView(l, products[l.ProductId], warehouses[l.WarehouseId], db.GetVersion(l)));
    }

    /// <summary>Crea el mínimo y máximo de ese producto y almacén, o cambia los que ya tiene.</summary>
    /// <param name="rowVersion">La que vio quien edita; <c>null</c> si para él aún no existe.</param>
    public async Task<Result<StockLevelView>> SaveAsync(
        Guid productId, Guid warehouseId, decimal minimum, decimal? maximum, uint? rowVersion, CancellationToken cancellationToken)
    {
        var allowed = await AuthorizeAsync(warehouseId, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<StockLevelView>(allowed.Error);
        }

        if (!(await organization.FindWarehousesAsync([warehouseId], cancellationToken)).TryGetValue(warehouseId, out var warehouse) ||
            warehouse.IsTransit)
        {
            return Result.Failure<StockLevelView>(InventoryErrors.WarehouseNotFound);
        }

        if (await catalog.FindAsync(productId, cancellationToken) is not { } product)
        {
            return Result.Failure<StockLevelView>(InventoryErrors.ProductNotFound);
        }

        if (product.Type != ProductType.Stockable || product.HasVariants)
        {
            return Result.Failure<StockLevelView>(InventoryErrors.ProductNotStockable.With("sku", product.Sku));
        }

        return await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var level = await db.StockLevels.FirstOrDefaultAsync(l => l.ProductId == productId && l.WarehouseId == warehouseId, ct);
                if ((level is null) != (rowVersion is null))
                {
                    return Result.Failure<StockLevelView>(CommonErrors.ConcurrencyConflict);
                }

                if (level is null)
                {
                    var created = StockLevel.Create(warehouse.CompanyId, warehouseId, productId, minimum, maximum);
                    if (created.IsFailure)
                    {
                        return Result.Failure<StockLevelView>(created.Error);
                    }

                    level = created.Value;
                    db.Add(level);
                }
                else
                {
                    db.ExpectVersion(level, rowVersion!.Value);
                    var changed = level.Change(minimum, maximum);
                    if (changed.IsFailure)
                    {
                        return Result.Failure<StockLevelView>(changed.Error);
                    }
                }

                await db.SaveChangesAsync(ct);
                return Result.Success(new StockLevelView(level, product, warehouse, db.GetVersion(level)));
            },
            cancellationToken);
    }

    /// <summary>El producto deja de tener mínimo y máximo en ese almacén.</summary>
    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var level = await db.ExecuteInTenantTransactionAsync(ct => db.StockLevels.FirstOrDefaultAsync(l => l.Id == id, ct), cancellationToken);
        if (level is null)
        {
            return Result.Failure(InventoryDocumentErrors.StockLevelNotFound);
        }

        var allowed = await AuthorizeAsync(level.WarehouseId, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        db.Remove(level);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private Task<Result> AuthorizeAsync(Guid warehouseId, CancellationToken cancellationToken) => access.AuthorizeAsync(
        InventoryPermissions.StockLevelManage, new DataScopeRef(DataScopeKind.Warehouse, warehouseId), cancellationToken);
}
