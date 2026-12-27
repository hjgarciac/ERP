using System.Text.Json.Serialization;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Inventory.Infrastructure;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Inventory.Endpoints;

/// <summary>Mínimos y máximos por producto y almacén. La sugerencia de reposición es un reporte (<c>/reports/replenishment</c>).</summary>
internal static class StockLevelEndpoints
{
    public static RouteGroupBuilder MapStockLevelEndpoints(this RouteGroupBuilder inventory)
    {
        var levels = inventory.MapGroup("/stock-levels");
        levels.MapGet("/", ListAsync).RequirePermissionInAnyScope(InventoryPermissions.StockRead).WithName("ListStockLevels");
        levels.MapPut("/", SaveAsync).RequirePermissionInAnyScope(InventoryPermissions.StockLevelManage)
            .RequireIdempotency<SaveStockLevelRequest>().WithValidation<SaveStockLevelRequest>().WithName("SaveStockLevel");
        levels.MapDelete("/{stockLevelId:guid}", DeleteAsync).RequirePermissionInAnyScope(InventoryPermissions.StockLevelManage)
            .RequireIdempotency<NoBody>().WithName("DeleteStockLevel");
        return inventory;
    }

    private static async Task<Ok<CursorPage<StockLevelResponse>>> ListAsync(
        Guid? productId, Guid? warehouseId, [AsParameters] PageRequest page, StockLevels levels, CancellationToken cancellationToken) =>
        TypedResults.Ok((await levels.ListAsync(productId, warehouseId, page, cancellationToken)).Map(StockLevelResponse.From));

    /// <summary>Crea o cambia el mínimo y el máximo de un producto en un almacén.</summary>
    private static async Task<Results<Ok<StockLevelResponse>, ProblemHttpResult>> SaveAsync(
        SaveStockLevelRequest request, StockLevels levels, CancellationToken cancellationToken)
    {
        var saved = await levels.SaveAsync(
            request.ProductId, request.WarehouseId, request.MinQuantity, request.MaxQuantity, request.RowVersion, cancellationToken);
        return saved.IsSuccess ? TypedResults.Ok(StockLevelResponse.From(saved.Value)) : saved.Error.ToTypedProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        Guid stockLevelId, StockLevels levels, CancellationToken cancellationToken)
    {
        var deleted = await levels.DeleteAsync(stockLevelId, cancellationToken);
        return deleted.IsSuccess ? TypedResults.NoContent() : deleted.Error.ToTypedProblem();
    }
}

/// <summary>Mínimo y máximo que se guardan para un producto en un almacén.</summary>
/// <param name="MinQuantity">En la unidad base del producto.</param>
/// <param name="MaxQuantity"><c>null</c> = sin máximo.</param>
/// <param name="RowVersion">La que devolvió la lista; <c>null</c> para crear.</param>
public sealed record SaveStockLevelRequest(
    Guid ProductId,
    Guid WarehouseId,
    [property: JsonNumberHandling(Json.Decimal)] decimal MinQuantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal? MaxQuantity,
    uint? RowVersion);

internal sealed class SaveStockLevelRequestValidator : AbstractValidator<SaveStockLevelRequest>
{
    public SaveStockLevelRequestValidator()
    {
        RuleFor(r => r.ProductId).NotEmpty();
        RuleFor(r => r.WarehouseId).NotEmpty();
        RuleFor(r => r.MinQuantity).PrecisionScale(19, 6, ignoreTrailingZeros: true);
        RuleFor(r => r.MaxQuantity).PrecisionScale(19, 6, ignoreTrailingZeros: true);
    }
}

/// <summary>Mínimo y máximo de un producto en un almacén.</summary>
/// <param name="Unit">Unidad base del producto: en ella están las cantidades.</param>
public sealed record StockLevelResponse(
    Guid Id,
    Guid ProductId,
    string Sku,
    string ProductName,
    string Unit,
    Guid WarehouseId,
    string WarehouseCode,
    string WarehouseName,
    [property: JsonNumberHandling(Json.Decimal)] decimal MinQuantity,
    [property: JsonNumberHandling(Json.Decimal)] decimal? MaxQuantity,
    uint RowVersion)
{
    internal static StockLevelResponse From(StockLevelView view) => new(
        view.Level.Id, view.Product.Id, view.Product.Sku, view.Product.Name, view.Product.BaseUnit, view.Warehouse.Id, view.Warehouse.Code,
        view.Warehouse.Name, view.Level.MinQuantity, view.Level.MaxQuantity, view.RowVersion);
}
