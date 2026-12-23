using System.Text.Json.Serialization;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Domain.Units;
using FluentValidation;

namespace Erp.Modules.Catalog.Endpoints;

public sealed record UnitsResponse(IReadOnlyList<UnitResponse> Items, IReadOnlyList<string> Categories);

/// <summary>Unidad de medida, ya con el nombre en el idioma del usuario.</summary>
/// <param name="Category"><c>unit</c>, <c>weight</c>, <c>volume</c> o <c>length</c>.</param>
/// <param name="Factor">Respecto a la de referencia de su categoría; <c>null</c> = depende del producto.</param>
/// <param name="Decimals">Con cuántos se puede llevar una cantidad: 0 si no se parte.</param>
/// <param name="Id">Solo en las propias: las estándar no se cambian.</param>
public sealed record UnitResponse(
    string Code,
    string Name,
    string Category,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal? Factor,
    int Decimals,
    bool IsActive,
    Guid? Id,
    uint? RowVersion)
{
    internal static UnitResponse From(UnitOfMeasure unit, uint rowVersion) => new(
        unit.Code, unit.Name, UnitCategoryNames.Of(unit.Category), unit.Factor, unit.Decimals, unit.IsActive, unit.Id, rowVersion);

    internal static UnitResponse Standard(Unit unit, string name) => new(
        unit.Code, name, UnitCategoryNames.Of(unit.Category), unit.Factor, unit.Decimals, IsActive: true, Id: null, RowVersion: null);
}

public sealed record CategoriesResponse(IReadOnlyList<CategoryResponse> Items);

public sealed record CategoryResponse(Guid Id, string Name, bool IsActive, uint RowVersion)
{
    internal static CategoryResponse From(ProductCategory category, uint rowVersion) => new(category.Id, category.Name, category.IsActive, rowVersion);
}

/// <summary>Lo que los paquetes de localización instalados permiten asignar a un producto.</summary>
/// <param name="Items">Categorías para los impuestos que se suman.</param>
/// <param name="WithholdingItems">Conceptos de retención.</param>
public sealed record TaxCategoriesResponse(IReadOnlyList<TaxCategoryResponse> Items, IReadOnlyList<TaxCategoryResponse> WithholdingItems);

/// <summary>Categoría fiscal que define un paquete de localización instalado.</summary>
public sealed record TaxCategoryResponse(string Key, string Name);

/// <summary>Producto o variante en la lista.</summary>
/// <param name="ParentId">Producto del que es variante; <c>null</c> si no lo es.</param>
/// <param name="TracksLots">Los documentos de inventario piden el lote de cada línea; <c>TracksExpiry</c>, además, su vencimiento al entrar.</param>
public sealed record ProductListItemResponse(
    Guid Id,
    Guid? ParentId,
    string Sku,
    string Name,
    string Type,
    string BaseUnit,
    Guid? CategoryId,
    bool IsActive,
    bool TracksLots,
    bool TracksSerials,
    bool TracksExpiry)
{
    internal static ProductListItemResponse From(Product product) => new(
        product.Id, product.ParentId, product.Sku, product.Name, ProductNames.Of(product.Type), product.BaseUnit, product.CategoryId,
        product.IsActive, product.TracksLots, product.TracksSerials, product.TracksExpiry);
}

/// <summary>Datos generales de un producto o una variante.</summary>
/// <param name="Type"><c>stockable</c>, <c>service</c> o <c>kit</c>.</param>
/// <param name="CostingMethod"><c>average</c> o <c>fifo</c>.</param>
/// <param name="RowVersion">Se devuelve al guardar, para detectar cambios simultáneos.</param>
public sealed record ProductResponse(
    Guid Id,
    Guid? ParentId,
    string Sku,
    string Name,
    Guid? CategoryId,
    string Type,
    string BaseUnit,
    bool TracksLots,
    bool TracksSerials,
    bool TracksExpiry,
    bool IsWeighable,
    string CostingMethod,
    string? TaxCategory,
    string? WithholdingCategory,
    bool IsActive,
    IReadOnlyList<VariantAttributeDto> Attributes,
    uint RowVersion)
{
    internal static ProductResponse From(Product product, uint rowVersion) => new(
        product.Id, product.ParentId, product.Sku, product.Name, product.CategoryId, ProductNames.Of(product.Type), product.BaseUnit,
        product.TracksLots, product.TracksSerials, product.TracksExpiry, product.IsWeighable, ProductNames.Of(product.CostingMethod),
        product.TaxCategory, product.WithholdingCategory, product.IsActive, [.. product.Attributes.Select(a => new VariantAttributeDto(a.Name, a.Value))], rowVersion);
}

/// <summary>Lo que distingue a una variante: «Talla» = «M».</summary>
public sealed record VariantAttributeDto(string? Name, string? Value);

/// <summary>Ficha de un producto o una variante. Los precios se piden aparte.</summary>
/// <param name="Parent">En una variante, su producto principal.</param>
/// <param name="Units">Las alternas; una variante usa las de su producto principal.</param>
/// <param name="Barcodes">Solo los de este producto, no los de sus variantes.</param>
public sealed record ProductDetailResponse(
    ProductResponse Product,
    ProductListItemResponse? Parent,
    IReadOnlyList<ProductUnitResponse> Units,
    IReadOnlyList<BarcodeResponse> Barcodes,
    IReadOnlyList<ProductResponse> Variants,
    IReadOnlyList<KitComponentResponse> Components);

/// <summary>Unidad alterna de un producto.</summary>
/// <param name="Factor">Unidades base que contiene.</param>
public sealed record ProductUnitResponse(
    string Unit,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Factor,
    bool ForPurchase,
    bool ForSale,
    bool ForStock,
    bool IsActive,
    uint RowVersion)
{
    internal static ProductUnitResponse From(ProductUnit unit, uint rowVersion) => new(
        unit.Unit, unit.Factor, unit.ForPurchase, unit.ForSale, unit.ForStock, unit.IsActive, rowVersion);
}

public sealed record BarcodeResponse(Guid Id, string Code, string Unit);

/// <summary>Producto y unidad que identifica un código de barras.</summary>
public sealed record BarcodeMatchResponse(Guid ProductId, string Unit);

/// <summary>Componente de un kit.</summary>
/// <param name="Quantity">Por cada kit, en esa unidad.</param>
public sealed record KitComponentResponse(
    Guid ComponentId,
    string Sku,
    string Name,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Quantity,
    string Unit,
    uint RowVersion);

/// <summary>Unidad de medida propia.</summary>
/// <param name="Code">Minúsculas sin tilde, números o guiones bajos. No cambia.</param>
public sealed record CreateUnitRequest(string? Code, string? Name, string? Category, decimal? Factor, int? Decimals);

public sealed record UpdateUnitRequest(string? Name, bool? IsActive, uint? RowVersion);

/// <summary>Cómo queda una categoría de productos.</summary>
/// <param name="RowVersion"><c>null</c> solo al crearla.</param>
public sealed record SaveCategoryRequest(string? Name, bool? IsActive, uint? RowVersion);

/// <summary>Producto nuevo.</summary>
/// <param name="Type">No cambia.</param>
/// <param name="BaseUnit">Unidad en la que se llevan las existencias. No cambia.</param>
public sealed record CreateProductRequest(
    string? Type,
    string? BaseUnit,
    string? Sku,
    string? Name,
    Guid? CategoryId,
    bool? TracksLots,
    bool? TracksSerials,
    bool? TracksExpiry,
    bool? IsWeighable,
    string? CostingMethod,
    string? TaxCategory,
    string? WithholdingCategory)
{
    internal ProductData ToData() => new(
        Sku, Name, CategoryId, TracksLots ?? false, TracksSerials ?? false, TracksExpiry ?? false, IsWeighable ?? false,
        CostingMethod is null ? Contracts.Products.CostingMethod.Average : ProductNames.ReadCosting(CostingMethod), TaxCategory,
        WithholdingCategory: WithholdingCategory);
}

public sealed record UpdateProductRequest(
    string? Sku,
    string? Name,
    Guid? CategoryId,
    bool? TracksLots,
    bool? TracksSerials,
    bool? TracksExpiry,
    bool? IsWeighable,
    string? CostingMethod,
    string? TaxCategory,
    string? WithholdingCategory,
    bool? IsActive,
    uint? RowVersion)
{
    internal ProductData ToData() => new(
        Sku, Name, CategoryId, TracksLots!.Value, TracksSerials!.Value, TracksExpiry!.Value, IsWeighable!.Value,
        ProductNames.ReadCosting(CostingMethod!), TaxCategory, IsActive!.Value, WithholdingCategory);
}

/// <summary>Cómo queda una unidad alterna.</summary>
/// <param name="Factor">Unidades base que contiene; <c>null</c> si la equivalencia es fija (12 por docena).</param>
/// <param name="RowVersion"><c>null</c> = el producto aún no la tenía.</param>
public sealed record SaveProductUnitRequest(
    decimal? Factor, bool? ForPurchase, bool? ForSale, bool? ForStock, bool? IsActive, uint? RowVersion)
{
    internal ProductUnitData ToData() => new(Factor, ForPurchase!.Value, ForSale!.Value, ForStock!.Value, IsActive!.Value);
}

/// <param name="Unit">Una de las del producto.</param>
public sealed record AddBarcodeRequest(string? Code, string? Unit);

/// <summary>Cómo queda una variante.</summary>
/// <param name="Attributes">Los mismos en todas las variantes del producto.</param>
/// <param name="RowVersion"><c>null</c> solo al crearla.</param>
public sealed record SaveVariantRequest(string? Sku, IReadOnlyList<VariantAttributeDto>? Attributes, bool? IsActive, uint? RowVersion)
{
    internal IReadOnlyList<VariantOption> ToAttributes() =>
        [.. Attributes!.Select(a => new VariantOption(a.Name ?? string.Empty, a.Value ?? string.Empty))];
}

/// <summary>Cómo queda un componente de un kit.</summary>
/// <param name="RowVersion"><c>null</c> = el kit aún no lo llevaba.</param>
public sealed record SaveKitComponentRequest(decimal? Quantity, string? Unit, uint? RowVersion);

internal sealed class CreateUnitRequestValidator : AbstractValidator<CreateUnitRequest>
{
    public CreateUnitRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty();
        RuleFor(r => r.Name).NotEmpty();
        RuleFor(r => r.Category).NotEmpty();
        RuleFor(r => r.Decimals).NotNull();
    }
}

internal sealed class UpdateUnitRequestValidator : AbstractValidator<UpdateUnitRequest>
{
    public UpdateUnitRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class SaveCategoryRequestValidator : AbstractValidator<SaveCategoryRequest>
{
    public SaveCategoryRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class CreateProductRequestValidator : AbstractValidator<CreateProductRequest>
{
    public CreateProductRequestValidator()
    {
        RuleFor(r => r.Type).NotEmpty().Must(t => string.IsNullOrEmpty(t) || ProductNames.FindType(t) is not null);
        RuleFor(r => r.BaseUnit).NotEmpty();
        RuleFor(r => r.Sku).NotEmpty();
        RuleFor(r => r.Name).NotEmpty();
        RuleFor(r => r.CostingMethod).Must(m => m is null || ProductNames.FindCosting(m) is not null);
    }
}

internal sealed class UpdateProductRequestValidator : AbstractValidator<UpdateProductRequest>
{
    public UpdateProductRequestValidator()
    {
        RuleFor(r => r.Sku).NotEmpty();
        RuleFor(r => r.Name).NotEmpty();
        RuleFor(r => r.TracksLots).NotNull();
        RuleFor(r => r.TracksSerials).NotNull();
        RuleFor(r => r.TracksExpiry).NotNull();
        RuleFor(r => r.IsWeighable).NotNull();
        RuleFor(r => r.CostingMethod).NotEmpty().Must(m => string.IsNullOrEmpty(m) || ProductNames.FindCosting(m) is not null);
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class SaveProductUnitRequestValidator : AbstractValidator<SaveProductUnitRequest>
{
    public SaveProductUnitRequestValidator()
    {
        RuleFor(r => r.ForPurchase).NotNull();
        RuleFor(r => r.ForSale).NotNull();
        RuleFor(r => r.ForStock).NotNull();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class AddBarcodeRequestValidator : AbstractValidator<AddBarcodeRequest>
{
    public AddBarcodeRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty();
        RuleFor(r => r.Unit).NotEmpty();
    }
}

internal sealed class SaveVariantRequestValidator : AbstractValidator<SaveVariantRequest>
{
    public SaveVariantRequestValidator()
    {
        RuleFor(r => r.Sku).NotEmpty();
        RuleFor(r => r.Attributes).NotEmpty();
        RuleForEach(r => r.Attributes).NotNull();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class SaveKitComponentRequestValidator : AbstractValidator<SaveKitComponentRequest>
{
    public SaveKitComponentRequestValidator()
    {
        RuleFor(r => r.Quantity).NotNull();
        RuleFor(r => r.Unit).NotEmpty();
    }
}
