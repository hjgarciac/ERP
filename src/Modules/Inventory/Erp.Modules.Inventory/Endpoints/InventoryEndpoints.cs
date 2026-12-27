using System.Text.Json.Serialization;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Inventory.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Inventory.Endpoints;

/// <summary>
/// Consultas de existencias y documentos propios del inventario. Las existencias también las mueven los documentos de otros
/// módulos, con <c>IInventoryApi</c>.
/// </summary>
internal static class InventoryEndpoints
{
    public const string RoutePrefix = "/api/v1/inventory";

    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var inventory = endpoints.MapGroup(RoutePrefix).WithTags("Inventory");
        inventory.MapGet("/stock", ListStockAsync).RequirePermissionInAnyScope(InventoryPermissions.StockRead).WithName("ListStock");
        inventory.MapGet("/availability", GetAvailabilityAsync)
            .RequirePermissionInAnyScope(InventoryPermissions.StockRead).WithName("GetStockAvailability");
        inventory.MapDocumentEndpoints();
        inventory.MapStockLevelEndpoints();
        return endpoints;
    }

    /// <summary>Saldos por producto, almacén, ubicación y lote, en los almacenes que alcanza el permiso. Sin los que están en cero.</summary>
    private static async Task<Ok<CursorPage<StockBalanceResponse>>> ListStockAsync(
        Guid? productId, Guid? warehouseId, [AsParameters] PageRequest page, InventoryQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok((await queries.ListStockAsync(productId, warehouseId, page, cancellationToken)).Map(StockBalanceResponse.From));

    /// <summary>Disponible de un producto en cada almacén que alcanza el permiso.</summary>
    private static async Task<Ok<StockAvailabilityResponse>> GetAvailabilityAsync(
        Guid productId, InventoryQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok(new StockAvailabilityResponse(
            productId, [.. (await queries.GetAvailabilityAsync(productId, cancellationToken)).Select(WarehouseStockResponse.From)]));
}

/// <summary>Saldo de un producto en un lugar.</summary>
/// <param name="Unit">Unidad base del producto: en ella están las cantidades.</param>
/// <param name="LocationId"><c>null</c> = directamente en el almacén.</param>
/// <param name="LotNumber"><c>null</c> si el producto no lleva lotes.</param>
/// <param name="ExpiresOn">Último día en que sirve el lote.</param>
/// <param name="IsExpired">Ya pasó ese día en la sucursal del almacén.</param>
/// <param name="Available">En mano menos lo reservado.</param>
/// <param name="InTransit">Viene en camino hacia este lugar; no cuenta en lo que hay en mano.</param>
public sealed record StockBalanceResponse(
    Guid Id,
    Guid ProductId,
    string Sku,
    string ProductName,
    string Unit,
    Guid WarehouseId,
    string WarehouseCode,
    string WarehouseName,
    string BranchCode,
    Guid? LocationId,
    string? LocationCode,
    string? LocationName,
    string? LotNumber,
    DateOnly? ExpiresOn,
    bool IsExpired,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal OnHand,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Reserved,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Available,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal InTransit)
{
    internal static StockBalanceResponse From(StockRow row)
    {
        var (balance, product, warehouse, location, lot) = row;
        return new StockBalanceResponse(
            balance.Id, product.Id, product.Sku, product.Name, product.BaseUnit, warehouse.Id, warehouse.Code, warehouse.Name,
            warehouse.BranchCode, location?.Id, location?.Code, location?.Name, lot?.Number, lot?.ExpiresOn,
            Fefo.IsExpired(lot?.ExpiresOn, warehouse.Today), balance.OnHand, balance.Reserved, balance.OnHand - balance.Reserved,
            balance.InTransit);
    }
}

public sealed record StockAvailabilityResponse(Guid ProductId, IReadOnlyList<WarehouseStockResponse> Warehouses);

/// <summary>Existencias de un producto en un almacén, sumando sus ubicaciones y lotes, en la unidad base.</summary>
public sealed record WarehouseStockResponse(
    Guid WarehouseId,
    string WarehouseCode,
    string WarehouseName,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal OnHand,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Reserved,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Available,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal InTransit)
{
    internal static WarehouseStockResponse From(WarehouseStock row) => new(
        row.Warehouse.Id, row.Warehouse.Code, row.Warehouse.Name, row.Stock.OnHand, row.Stock.Reserved,
        row.Stock.OnHand - row.Stock.Reserved, row.Stock.InTransit);
}
