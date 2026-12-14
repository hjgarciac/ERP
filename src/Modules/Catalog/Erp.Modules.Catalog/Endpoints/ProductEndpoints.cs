using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Catalog.Application;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Catalog.Endpoints;

internal static class ProductEndpoints
{
    public static void MapProductEndpoints(this RouteGroupBuilder catalog)
    {
        var products = catalog.MapGroup("/products");
        products.MapGet("/", ListAsync).RequirePermissionInAnyScope(CatalogPermissions.ProductsRead).WithName("ListProducts");
        products.MapPost("/", CreateAsync).Writes<CreateProductRequest>(CatalogPermissions.ProductsWrite).WithName("CreateProduct");
        products.MapGet("/by-barcode", FindByBarcodeAsync)
            .RequirePermissionInAnyScope(CatalogPermissions.ProductsRead).WithName("FindProductByBarcode");
        products.MapGet("/{productId:guid}", GetAsync).RequirePermissionInAnyScope(CatalogPermissions.ProductsRead).WithName("GetProduct");
        products.MapPut("/{productId:guid}", UpdateAsync)
            .Writes<UpdateProductRequest>(CatalogPermissions.ProductsWrite).WithName("UpdateProduct");
        products.MapPut("/{productId:guid}/uoms/{unit}", SaveUnitAsync)
            .Writes<SaveProductUnitRequest>(CatalogPermissions.ProductsWrite).WithName("SaveProductUnit");
        products.MapPost("/{productId:guid}/barcodes", AddBarcodeAsync)
            .Writes<AddBarcodeRequest>(CatalogPermissions.ProductsWrite).WithName("AddProductBarcode");
        products.MapDelete("/{productId:guid}/barcodes/{barcodeId:guid}", RemoveBarcodeAsync)
            .RequirePermission(CatalogPermissions.ProductsWrite).RequireIdempotency<NoBody>().WithName("RemoveProductBarcode");
        products.MapPost("/{productId:guid}/variants", CreateVariantAsync)
            .Writes<SaveVariantRequest>(CatalogPermissions.ProductsWrite).WithName("CreateProductVariant");
        products.MapPut("/{productId:guid}/variants/{variantId:guid}", UpdateVariantAsync)
            .Writes<SaveVariantRequest>(CatalogPermissions.ProductsWrite).WithName("UpdateProductVariant");
        products.MapPut("/{productId:guid}/components/{componentId:guid}", SaveComponentAsync)
            .Writes<SaveKitComponentRequest>(CatalogPermissions.ProductsWrite).WithName("SaveKitComponent");
        products.MapDelete("/{productId:guid}/components/{componentId:guid}", RemoveComponentAsync)
            .RequirePermission(CatalogPermissions.ProductsWrite).RequireIdempotency<NoBody>().WithName("RemoveKitComponent");
    }

    /// <summary>Productos y variantes, por nombre.</summary>
    /// <param name="search">Palabras del nombre o el SKU, o un código de barras completo.</param>
    private static async Task<Results<Ok<CursorPage<ProductListItemResponse>>, ProblemHttpResult>> ListAsync(
        string? search, Guid? categoryId, string? type, bool? isActive, [AsParameters] PageRequest page, CatalogQueries queries,
        CancellationToken cancellationToken)
    {
        var known = ProductNames.FindType(type);
        if (search?.Length > SearchTerms.MaxLength || (type is not null && known is null))
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var found = await queries.ListProductsAsync(new ProductFilter(search, categoryId, known, isActive), page, cancellationToken);
        return TypedResults.Ok(found.Map(ProductListItemResponse.From));
    }

    private static async Task<Results<Ok<BarcodeMatchResponse>, ProblemHttpResult>> FindByBarcodeAsync(
        string code, ICatalogProductsApi products, CancellationToken cancellationToken) =>
        await products.FindByBarcodeAsync(code, cancellationToken) is { } match
            ? TypedResults.Ok(new BarcodeMatchResponse(match.ProductId, match.Unit))
            : ProductPartErrors.BarcodeNotFound.ToTypedProblem();

    private static async Task<Results<Ok<ProductDetailResponse>, ProblemHttpResult>> GetAsync(
        Guid productId, IProductRepository repository, CatalogQueries queries, CancellationToken cancellationToken)
    {
        if (await repository.FindAsync(productId, cancellationToken) is not { } product)
        {
            return ProductErrors.NotFound.ToTypedProblem();
        }

        var parent = product.ParentId is { } parentId ? await repository.FindAsync(parentId, cancellationToken) : null;
        var components = await repository.ListComponentsAsync(productId, cancellationToken);
        var componentProducts = await queries.FindProductsAsync([.. components.Select(c => c.ComponentId)], cancellationToken);
        return TypedResults.Ok(new ProductDetailResponse(
            ProductResponse.From(product, repository.GetRowVersion(product)),
            parent is null ? null : ProductListItemResponse.From(parent),
            [.. (await repository.ListUnitsAsync(product.FamilyId, cancellationToken))
                .Select(u => ProductUnitResponse.From(u, repository.GetRowVersion(u)))],
            [.. (await repository.ListBarcodesAsync(productId, cancellationToken)).Select(b => new BarcodeResponse(b.Id, b.Code, b.Unit))],
            [.. (await repository.ListVariantsAsync(productId, cancellationToken))
                .Select(v => ProductResponse.From(v, repository.GetRowVersion(v)))],
            [.. components.Select(c => ToResponse(c, componentProducts[c.ComponentId], repository))]));
    }

    private static async Task<Results<Created<ProductResponse>, ProblemHttpResult>> CreateAsync(
        CreateProductRequest request, ProductAdministration administration, IProductRepository repository, CancellationToken cancellationToken)
    {
        var result = await administration.CreateAsync(
            ProductNames.ReadType(request.Type!), request.BaseUnit, request.ToData(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created(
                $"{CatalogEndpoints.RoutePrefix}/products/{result.Value.Id}",
                ProductResponse.From(result.Value, repository.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<ProductResponse>, ProblemHttpResult>> UpdateAsync(
        Guid productId, UpdateProductRequest request, ProductAdministration administration, IProductRepository repository,
        CancellationToken cancellationToken) =>
        (await administration.UpdateAsync(productId, request.ToData(), request.RowVersion, cancellationToken))
        .ToResponse(p => ProductResponse.From(p, repository.GetRowVersion(p)));

    private static async Task<Results<Ok<ProductUnitResponse>, ProblemHttpResult>> SaveUnitAsync(
        Guid productId, string unit, SaveProductUnitRequest request, ProductAdministration administration, IProductRepository repository,
        CancellationToken cancellationToken) =>
        (await administration.SaveUnitAsync(productId, unit, request.ToData(), request.RowVersion, cancellationToken))
        .ToResponse(u => ProductUnitResponse.From(u, repository.GetRowVersion(u)));

    private static async Task<Results<Ok<BarcodeResponse>, ProblemHttpResult>> AddBarcodeAsync(
        Guid productId, AddBarcodeRequest request, ProductAdministration administration, CancellationToken cancellationToken) =>
        (await administration.AddBarcodeAsync(productId, request.Code, request.Unit, cancellationToken))
        .ToResponse(b => new BarcodeResponse(b.Id, b.Code, b.Unit));

    private static async Task<Results<NoContent, ProblemHttpResult>> RemoveBarcodeAsync(
        Guid productId, Guid barcodeId, ProductAdministration administration, CancellationToken cancellationToken)
    {
        var result = await administration.RemoveBarcodeAsync(productId, barcodeId, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<ProductResponse>, ProblemHttpResult>> CreateVariantAsync(
        Guid productId, SaveVariantRequest request, ProductAdministration administration, IProductRepository repository,
        CancellationToken cancellationToken) =>
        (await administration.CreateVariantAsync(productId, request.Sku, request.ToAttributes(), cancellationToken))
        .ToResponse(v => ProductResponse.From(v, repository.GetRowVersion(v)));

    private static async Task<Results<Ok<ProductResponse>, ProblemHttpResult>> UpdateVariantAsync(
        Guid productId, Guid variantId, SaveVariantRequest request, ProductAdministration administration, IProductRepository repository,
        CancellationToken cancellationToken) =>
        (await administration.UpdateVariantAsync(
            productId, variantId, request.Sku, request.ToAttributes(), request.IsActive!.Value, request.RowVersion, cancellationToken))
        .ToResponse(v => ProductResponse.From(v, repository.GetRowVersion(v)));

    private static async Task<Results<Ok<KitComponentResponse>, ProblemHttpResult>> SaveComponentAsync(
        Guid productId, Guid componentId, SaveKitComponentRequest request, ProductAdministration administration,
        IProductRepository repository, CancellationToken cancellationToken)
    {
        var result = await administration.SaveComponentAsync(
            productId, componentId, request.Quantity!.Value, request.Unit, request.RowVersion, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(ToResponse(result.Value, (await repository.FindAsync(componentId, cancellationToken))!, repository))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RemoveComponentAsync(
        Guid productId, Guid componentId, ProductAdministration administration, CancellationToken cancellationToken)
    {
        var result = await administration.RemoveComponentAsync(productId, componentId, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
    }

    private static KitComponentResponse ToResponse(KitComponent component, Product product, IProductRepository repository) => new(
        component.ComponentId, product.Sku, product.Name, component.Quantity, component.Unit, repository.GetRowVersion(component));
}
