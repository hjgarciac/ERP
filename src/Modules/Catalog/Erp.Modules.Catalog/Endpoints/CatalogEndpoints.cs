using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Translations;
using Erp.BuildingBlocks.Validation;
using Erp.Localization.Abstractions.Companies;
using Erp.Modules.Catalog.Application;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Catalog.Endpoints;

/// <summary>
/// El catálogo es de todo el tenant: lo lee quien tenga el permiso en cualquier alcance y lo cambia quien lo tenga en todo el
/// tenant.
/// </summary>
internal static class CatalogEndpoints
{
    public const string RoutePrefix = "/api/v1/catalog";

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var catalog = endpoints.MapGroup(RoutePrefix).WithTags("Catalog");
        catalog.MapGet("/uoms", ListUnitsAsync).RequirePermissionInAnyScope(CatalogPermissions.ProductsRead).WithName("ListUnits");
        catalog.MapPost("/uoms", CreateUnitAsync).Writes<CreateUnitRequest>(CatalogPermissions.ProductsWrite).WithName("CreateUnit");
        catalog.MapPut("/uoms/{unitId:guid}", UpdateUnitAsync)
            .Writes<UpdateUnitRequest>(CatalogPermissions.ProductsWrite).WithName("UpdateUnit");
        catalog.MapGet("/categories", ListCategoriesAsync)
            .RequirePermissionInAnyScope(CatalogPermissions.ProductsRead).WithName("ListProductCategories");
        catalog.MapPost("/categories", CreateCategoryAsync)
            .Writes<SaveCategoryRequest>(CatalogPermissions.ProductsWrite).WithName("CreateProductCategory");
        catalog.MapPut("/categories/{categoryId:guid}", UpdateCategoryAsync)
            .Writes<SaveCategoryRequest>(CatalogPermissions.ProductsWrite).WithName("UpdateProductCategory");
        catalog.MapGet("/tax-categories", ListTaxCategoriesAsync)
            .RequirePermissionInAnyScope(CatalogPermissions.ProductsRead).WithName("ListProductTaxCategories");
        catalog.MapProductEndpoints();
        catalog.MapPriceEndpoints();
        return endpoints;
    }

    internal static RouteHandlerBuilder Writes<TRequest>(this RouteHandlerBuilder endpoint, string permission)
        where TRequest : class =>
        endpoint.RequirePermission(permission).RequireIdempotency<TRequest>().WithValidation<TRequest>();

    internal static Results<Ok<TResponse>, ProblemHttpResult> ToResponse<T, TResponse>(this Result<T> result, Func<T, TResponse> map) =>
        result.IsSuccess ? TypedResults.Ok(map(result.Value)) : result.Error.ToTypedProblem();

    private static Func<string, string> TextsFor(HttpRequest request, TranslationCatalog translations)
    {
        var language = translations.Resolve(
            request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1).Select(l => l.Value.Value));
        return key => translations.Find(language, key) ?? key;
    }

    /// <summary>Unidades estándar y propias, también las inactivas: un producto puede seguir usándolas.</summary>
    private static async Task<Ok<UnitsResponse>> ListUnitsAsync(
        HttpRequest request, TranslationCatalog translations, IProductRepository repository, CancellationToken cancellationToken)
    {
        var text = TextsFor(request, translations);
        return TypedResults.Ok(new UnitsResponse(
            [
                .. StandardUnits.All.Select(u => UnitResponse.Standard(u, text(u.NameKey))),
                .. (await repository.ListOwnUnitsAsync(cancellationToken)).Select(u => UnitResponse.From(u, repository.GetRowVersion(u))),
            ],
            UnitCategoryNames.All));
    }

    private static async Task<Results<Ok<UnitResponse>, ProblemHttpResult>> CreateUnitAsync(
        CreateUnitRequest request, UnitAdministration administration, IProductRepository repository, CancellationToken cancellationToken) =>
        (await administration.CreateUnitAsync(
            request.Code, request.Name, request.Category, request.Factor, request.Decimals!.Value, cancellationToken))
        .ToResponse(u => UnitResponse.From(u, repository.GetRowVersion(u)));

    private static async Task<Results<Ok<UnitResponse>, ProblemHttpResult>> UpdateUnitAsync(
        Guid unitId, UpdateUnitRequest request, UnitAdministration administration, IProductRepository repository,
        CancellationToken cancellationToken) =>
        (await administration.UpdateUnitAsync(unitId, request.Name, request.IsActive!.Value, request.RowVersion, cancellationToken))
        .ToResponse(u => UnitResponse.From(u, repository.GetRowVersion(u)));

    private static async Task<Ok<CategoriesResponse>> ListCategoriesAsync(IProductRepository repository, CancellationToken cancellationToken) =>
        TypedResults.Ok(new CategoriesResponse(
            [.. (await repository.ListCategoriesAsync(cancellationToken)).Select(c => CategoryResponse.From(c, repository.GetRowVersion(c)))]));

    private static Task<Results<Ok<CategoryResponse>, ProblemHttpResult>> CreateCategoryAsync(
        SaveCategoryRequest request, UnitAdministration administration, IProductRepository repository, CancellationToken cancellationToken) =>
        SaveCategoryAsync(null, request, administration, repository, cancellationToken);

    private static Task<Results<Ok<CategoryResponse>, ProblemHttpResult>> UpdateCategoryAsync(
        Guid categoryId, SaveCategoryRequest request, UnitAdministration administration, IProductRepository repository,
        CancellationToken cancellationToken) =>
        SaveCategoryAsync(categoryId, request, administration, repository, cancellationToken);

    private static async Task<Results<Ok<CategoryResponse>, ProblemHttpResult>> SaveCategoryAsync(
        Guid? id, SaveCategoryRequest request, UnitAdministration administration, IProductRepository repository,
        CancellationToken cancellationToken)
    {
        Result<ProductCategory> result = await administration.SaveCategoryAsync(
            id, request.Name, request.IsActive!.Value, request.RowVersion, cancellationToken);
        return result.ToResponse(c => CategoryResponse.From(c, repository.GetRowVersion(c)));
    }

    private static async Task<Ok<TaxCategoriesResponse>> ListTaxCategoriesAsync(
        HttpRequest request, TranslationCatalog translations, ProductTaxCategoryCatalog taxCategories, ITenantCountries countries,
        CancellationToken cancellationToken)
    {
        var offered = await countries.GetAsync(cancellationToken);
        var text = TextsFor(request, translations);
        IReadOnlyList<TaxCategoryResponse> Of(ProductTaxCategoryKind kind) =>
            [.. taxCategories.Of(kind, offered).Select(c => new TaxCategoryResponse(c.Key, text(c.NameKey)))];
        return TypedResults.Ok(new TaxCategoriesResponse(Of(ProductTaxCategoryKind.Tax), Of(ProductTaxCategoryKind.Withholding)));
    }
}
