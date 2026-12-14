using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Prices;

/// <summary>Errores de las listas y los precios; sus códigos son contrato público.</summary>
public static class PriceErrors
{
    public static readonly Error ListNotFound = Error.NotFound("catalog.price_list.not_found", "La lista de precios no existe.");

    public static readonly Error ListNameInvalid = Error.Validation(
        "catalog.price_list.name_invalid", "Escriba el nombre de la lista, de hasta 100 caracteres.");

    public static readonly Error ListNameTaken = Error.Conflict("catalog.price_list.name_taken", "Ya hay una lista de precios con ese nombre.");

    public static readonly Error CurrencyNotEnabled = Error.Validation(
        "catalog.price_list.currency_not_enabled", "La moneda de la lista no está habilitada.");

    /// <summary>Si no, dejaría sin precio a los clientes que no tienen lista propia sin que nadie lo notara.</summary>
    public static readonly Error DefaultMustBeActive = Error.Validation(
        "catalog.price_list.default_must_be_active", "La lista predeterminada debe estar activa.");

    public static readonly Error ValidityInvalid = Error.Validation(
        "catalog.price.validity_invalid", "La vigencia no puede terminar antes de empezar.");

    public static readonly Error ValidityOverlap = Error.Conflict(
        "catalog.price.validity_overlap", "Ya hay un precio para ese producto, unidad y cantidad en parte de esas fechas.");

    public static readonly Error PriceNotFound = Error.NotFound("catalog.price.not_found", "No hay un precio vigente para ese producto.");

    public static readonly Error LineNotFound = Error.NotFound("catalog.price.line_not_found", "El precio no existe.");

    public static readonly Error PriceInvalid = Error.Validation(
        "catalog.price.invalid", "El precio debe ser cero o más, con hasta 8 decimales.");

    public static readonly Error MinQuantityInvalid = Error.Validation(
        "catalog.price.min_quantity_invalid", "La cantidad mínima debe ser cero o más, con hasta 6 decimales.");

    public static readonly Error UnitNotForSale = Error.Validation(
        "catalog.price.unit_not_for_sale", "El producto no se vende en esa unidad de medida.");

    public static readonly Error QuantityRequired = Error.Validation("catalog.price.quantity_required", "La cantidad debe ser mayor que cero.");
}
