using System.Text.Json.Serialization;
using Erp.Modules.Catalog.Contracts.Prices;
using Erp.Modules.Catalog.Domain.Prices;
using Erp.Modules.Catalog.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Catalog.Endpoints;

/// <param name="Currencies">Monedas habilitadas, para crear una lista.</param>
public sealed record PriceListsResponse(IReadOnlyList<CatalogPriceListResponse> Items, IReadOnlyList<string> Currencies);

/// <summary>Lista de precios de venta.</summary>
/// <param name="Currency">ISO 4217. No cambia.</param>
/// <param name="PricesIncludeTax">Sus precios ya llevan los impuestos.</param>
/// <param name="IsDefault">La que se usa con esa moneda si el cliente no tiene lista propia o la suya no trae el producto.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
public sealed record CatalogPriceListResponse(
    Guid Id,
    string Name,
    string Currency,
    bool PricesIncludeTax,
    bool IsDefault,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    bool IsActive,
    uint RowVersion)
{
    internal static CatalogPriceListResponse From(PriceList list, uint rowVersion) => new(
        list.Id, list.Name, list.Currency, list.PricesIncludeTax, list.IsDefault, list.ValidFrom, list.ValidTo, list.IsActive, rowVersion);
}

/// <summary>Precio en una lista, con su producto.</summary>
public sealed record PriceRowResponse(PriceResponse Price, string Sku, string ProductName)
{
    internal static PriceRowResponse From(PriceRow row) => new(PriceResponse.From(row.Item, row.RowVersion), row.Sku, row.ProductName);
}

/// <summary>Precio de un producto en una lista.</summary>
/// <param name="Unit">Unidad a la que corresponde el precio.</param>
/// <param name="MinQuantity">Desde cuántas de esa unidad aplica; 0 = desde cualquiera.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
/// <param name="IsVoided">Se registró por error: no rige en ninguna fecha.</param>
public sealed record PriceResponse(
    Guid Id,
    Guid PriceListId,
    Guid ProductId,
    string Unit,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal MinQuantity,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Price,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    bool IsVoided,
    uint RowVersion)
{
    internal static PriceResponse From(PriceListItem item, uint rowVersion) => new(
        item.Id, item.PriceListId, item.ProductId, item.Unit, item.MinQuantity, item.Price, item.ValidFrom, item.ValidTo, item.IsVoided,
        rowVersion);
}

/// <summary>Precio que corresponde a una venta.</summary>
/// <param name="UnitPrice">Por cada unidad pedida, sin redondear a los decimales de la moneda.</param>
/// <param name="PricedUnit">Unidad del precio registrado: si no es la pedida, es la base y se multiplicó por el factor.</param>
/// <param name="BaseQuantity">La cantidad pedida, en la unidad base.</param>
public sealed record ResolvedPriceResponse(
    Guid PriceId,
    Guid PriceListId,
    string PriceListName,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal UnitPrice,
    string Currency,
    bool IncludesTax,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal MinQuantity,
    string PricedUnit,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal BaseQuantity)
{
    internal static ResolvedPriceResponse From(ResolvedPrice price) => new(
        price.PriceId, price.PriceListId, price.PriceListName, price.UnitPrice, price.Currency, price.IncludesTax, price.MinQuantity,
        price.PricedUnit, price.BaseQuantity);
}

/// <summary>Lista nueva.</summary>
public sealed record CreatePriceListRequest(
    string? Name, string? Currency, bool? PricesIncludeTax, bool? IsDefault, DateOnly? ValidFrom, DateOnly? ValidTo)
{
    internal PriceListData ToData() => new(Name, PricesIncludeTax!.Value, IsDefault!.Value, ValidFrom, ValidTo);
}

public sealed record UpdatePriceListRequest(
    string? Name, bool? PricesIncludeTax, bool? IsDefault, DateOnly? ValidFrom, DateOnly? ValidTo, bool? IsActive, uint? RowVersion)
{
    internal PriceListData ToData() => new(Name, PricesIncludeTax!.Value, IsDefault!.Value, ValidFrom, ValidTo, IsActive!.Value);
}

/// <summary>Precio nuevo. Si el anterior de la misma escala no tenía fin, termina el día antes.</summary>
/// <param name="MinQuantity"><c>null</c> = desde cualquier cantidad.</param>
public sealed record RegisterPriceRequest(
    Guid? PriceListId, Guid? ProductId, string? Unit, decimal? MinQuantity, decimal? Price, DateOnly? ValidFrom, DateOnly? ValidTo)
{
    internal PriceData ToData() => new(
        PriceListId!.Value, ProductId!.Value, Unit!, MinQuantity ?? 0, Price!.Value, ValidFrom!.Value, ValidTo);
}

/// <summary>Cambio de fin de un precio.</summary>
/// <param name="ValidTo"><c>null</c> = vuelve a no tener fin.</param>
public sealed record EndPriceRequest(DateOnly? ValidTo, uint? RowVersion);

internal sealed class CreatePriceListRequestValidator : AbstractValidator<CreatePriceListRequest>
{
    public CreatePriceListRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty();
        RuleFor(r => r.Currency).NotEmpty();
        RuleFor(r => r.PricesIncludeTax).NotNull();
        RuleFor(r => r.IsDefault).NotNull();
    }
}

internal sealed class UpdatePriceListRequestValidator : AbstractValidator<UpdatePriceListRequest>
{
    public UpdatePriceListRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty();
        RuleFor(r => r.PricesIncludeTax).NotNull();
        RuleFor(r => r.IsDefault).NotNull();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class RegisterPriceRequestValidator : AbstractValidator<RegisterPriceRequest>
{
    public RegisterPriceRequestValidator()
    {
        RuleFor(r => r.PriceListId).NotNull();
        RuleFor(r => r.ProductId).NotNull();
        RuleFor(r => r.Unit).NotEmpty();
        RuleFor(r => r.Price).NotNull();
        RuleFor(r => r.ValidFrom).NotNull();
    }
}

/// <summary>Sin reglas de campo: la versión que falta es un conflicto, como en el resto de la Api.</summary>
internal sealed class EndPriceRequestValidator : AbstractValidator<EndPriceRequest>;
