using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Catalog.Application;
using Erp.Modules.Catalog.Contracts.Prices;
using Erp.Modules.Catalog.Infrastructure;
using Erp.Modules.Currencies.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Catalog.Endpoints;

internal static class PriceEndpoints
{
    public static void MapPriceEndpoints(this RouteGroupBuilder catalog)
    {
        catalog.MapGet("/price-lists", ListPriceListsAsync)
            .RequirePermissionInAnyScope(CatalogPermissions.PricesRead).WithName("ListPriceLists");
        catalog.MapPost("/price-lists", CreatePriceListAsync)
            .Writes<CreatePriceListRequest>(CatalogPermissions.PricesWrite).WithName("CreatePriceList");
        catalog.MapPut("/price-lists/{priceListId:guid}", UpdatePriceListAsync)
            .Writes<UpdatePriceListRequest>(CatalogPermissions.PricesWrite).WithName("UpdatePriceList");
        catalog.MapGet("/prices", ListPricesAsync).RequirePermissionInAnyScope(CatalogPermissions.PricesRead).WithName("ListPrices");
        catalog.MapGet("/prices/resolve", ResolveAsync).RequirePermissionInAnyScope(CatalogPermissions.PricesRead).WithName("ResolvePrice");
        catalog.MapPost("/prices", RegisterPriceAsync).Writes<RegisterPriceRequest>(CatalogPermissions.PricesWrite).WithName("RegisterPrice");
        catalog.MapPut("/prices/{priceId:guid}", EndPriceAsync)
            .Writes<EndPriceRequest>(CatalogPermissions.PricesWrite).WithName("EndPrice");
        catalog.MapDelete("/prices/{priceId:guid}", VoidPriceAsync)
            .RequirePermission(CatalogPermissions.PricesWrite).RequireIdempotency<NoBody>().WithName("VoidPrice");
    }

    private static async Task<Ok<PriceListsResponse>> ListPriceListsAsync(
        IPriceRepository prices, ICurrenciesApi currencies, CancellationToken cancellationToken) =>
        TypedResults.Ok(new PriceListsResponse(
            [.. (await prices.ListPriceListsAsync(cancellationToken)).Select(l => CatalogPriceListResponse.From(l, prices.GetRowVersion(l)))],
            [.. (await currencies.ListEnabledAsync(cancellationToken)).Select(c => c.Code)]));

    private static async Task<Results<Ok<CatalogPriceListResponse>, ProblemHttpResult>> CreatePriceListAsync(
        CreatePriceListRequest request, PriceAdministration administration, IPriceRepository prices, CancellationToken cancellationToken) =>
        (await administration.CreateListAsync(request.Currency, request.ToData(), cancellationToken))
        .ToResponse(l => CatalogPriceListResponse.From(l, prices.GetRowVersion(l)));

    private static async Task<Results<Ok<CatalogPriceListResponse>, ProblemHttpResult>> UpdatePriceListAsync(
        Guid priceListId, UpdatePriceListRequest request, PriceAdministration administration, IPriceRepository prices,
        CancellationToken cancellationToken) =>
        (await administration.UpdateListAsync(priceListId, request.ToData(), request.RowVersion, cancellationToken))
        .ToResponse(l => CatalogPriceListResponse.From(l, prices.GetRowVersion(l)));

    /// <summary>Precios registrados, por producto, unidad y escala.</summary>
    /// <param name="productId">También los de su producto principal, si es una variante.</param>
    /// <param name="on">Solo los que rigen ese día; sin ella, todo el historial.</param>
    /// <param name="search">Palabras del nombre o el SKU del producto, o un código de barras completo.</param>
    private static async Task<Results<Ok<CursorPage<PriceRowResponse>>, ProblemHttpResult>> ListPricesAsync(
        Guid? priceListId, Guid? productId, DateOnly? on, string? search, [AsParameters] PageRequest page, CatalogQueries queries,
        CancellationToken cancellationToken)
    {
        if (search?.Length > SearchTerms.MaxLength)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var found = await queries.ListPricesAsync(new PriceFilter(priceListId, productId, on, search), page, cancellationToken);
        return TypedResults.Ok(found.Map(PriceRowResponse.From));
    }

    /// <summary>Precio que corresponde a una venta: la lista del cliente, la fecha, la unidad y la escala.</summary>
    /// <param name="date">La del documento.</param>
    /// <param name="partyId">Cliente; sin él, la lista predeterminada de la moneda.</param>
    private static async Task<Results<Ok<ResolvedPriceResponse>, ProblemHttpResult>> ResolveAsync(
        Guid productId, string unit, decimal quantity, string currency, DateOnly date, Guid? partyId, IPriceResolver resolver,
        CancellationToken cancellationToken) =>
        (await resolver.ResolveAsync(new PriceRequest(productId, unit, quantity, currency, date, partyId), cancellationToken))
        .ToResponse(ResolvedPriceResponse.From);

    private static async Task<Results<Ok<PriceResponse>, ProblemHttpResult>> RegisterPriceAsync(
        RegisterPriceRequest request, PriceAdministration administration, IPriceRepository prices, CancellationToken cancellationToken) =>
        (await administration.RegisterAsync(request.ToData(), cancellationToken))
        .ToResponse(p => PriceResponse.From(p, prices.GetRowVersion(p)));

    private static async Task<Results<Ok<PriceResponse>, ProblemHttpResult>> EndPriceAsync(
        Guid priceId, EndPriceRequest request, PriceAdministration administration, IPriceRepository prices,
        CancellationToken cancellationToken) =>
        (await administration.EndAsync(priceId, request.ValidTo, request.RowVersion, cancellationToken))
        .ToResponse(p => PriceResponse.From(p, prices.GetRowVersion(p)));

    private static async Task<Results<NoContent, ProblemHttpResult>> VoidPriceAsync(
        Guid priceId, PriceAdministration administration, CancellationToken cancellationToken)
    {
        var result = await administration.VoidAsync(priceId, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
    }
}
