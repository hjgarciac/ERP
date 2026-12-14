using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>Saldo con los nombres que se muestran.</summary>
internal sealed record StockRow(StockBalance Balance, ProductDto Product, WarehouseDto Warehouse, LocationDto? Location, Lot? Lot);

/// <summary>Disponible de un producto en un almacén.</summary>
internal sealed record WarehouseStock(StockAvailability Stock, WarehouseDto Warehouse);

/// <summary>Consultas de pantalla, ya limitadas a los almacenes que el usuario puede ver.</summary>
internal sealed class InventoryQueries(
    InventoryDbContext db, IStockReader reader, IAccessControl access, ICatalogProductsApi catalog, IOrganizationDirectory organization)
{
    private static readonly Keyset<StockBalance> ByProduct =
        Keyset.For<StockBalance>().Ascending(b => b.ProductId).Ascending(b => b.WarehouseId).Unique(b => b.Id);

    /// <summary>Saldos por almacén, ubicación y lote. No trae los que quedaron en cero.</summary>
    public async Task<CursorPage<StockRow>> ListStockAsync(
        Guid? productId, Guid? warehouseId, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(InventoryPermissions.StockRead, DataScopeKind.Warehouse, cancellationToken);
        var query = db.Balances.AsNoTracking().WhereInScope(allowed, b => b.WarehouseId)
            .Where(b => b.OnHand != 0 || b.Reserved != 0 || b.InTransit != 0);
        query = productId is null ? query : query.Where(b => b.ProductId == productId);
        query = warehouseId is null ? query : query.Where(b => b.WarehouseId == warehouseId);

        var (found, lots) = await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var balances = await query.ToCursorPageAsync(ByProduct, page, ct);
                var products = balances.Items.Where(b => b.LotId is not null).Select(b => b.ProductId).Distinct().ToList();
                var ids = balances.Items.Where(b => b.LotId is not null).Select(b => b.LotId!.Value).Distinct().ToList();
                return (balances, await db.Lots.AsNoTracking()
                    .Where(l => products.Contains(l.ProductId) && ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct));
            },
            cancellationToken);
        var names = await catalog.FindManyAsync([.. found.Items.Select(b => b.ProductId).Distinct()], cancellationToken);
        var warehouses = await organization.FindWarehousesAsync([.. found.Items.Select(b => b.WarehouseId).Distinct()], cancellationToken);
        var locations = await organization.FindLocationsAsync(
            [.. found.Items.Where(b => b.LocationId is not null).Select(b => b.LocationId!.Value).Distinct()], cancellationToken);
        return found.Map(b => new StockRow(
            b, names[b.ProductId], warehouses[b.WarehouseId], b.LocationId is { } location ? locations[location] : null,
            b.LotId is { } lot ? lots[lot] : null));
    }

    /// <summary>Disponible de un producto en cada almacén que lo ha tenido.</summary>
    public async Task<IReadOnlyList<WarehouseStock>> GetAvailabilityAsync(Guid productId, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(InventoryPermissions.StockRead, DataScopeKind.Warehouse, cancellationToken);
        var stock = (await reader.GetAvailabilityAsync([productId], cancellationToken)).Where(s => allowed.Contains(s.WarehouseId)).ToList();
        var warehouses = await organization.FindWarehousesAsync([.. stock.Select(s => s.WarehouseId)], cancellationToken);
        return [.. stock.Select(s => new WarehouseStock(s, warehouses[s.WarehouseId])).OrderBy(s => s.Warehouse.Code, StringComparer.Ordinal)];
    }
}
