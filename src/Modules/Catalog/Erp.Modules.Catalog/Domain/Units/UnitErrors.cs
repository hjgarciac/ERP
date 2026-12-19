using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Units;

/// <summary>Errores de las unidades de medida; sus códigos son contrato público.</summary>
public static class UnitErrors
{
    public static readonly Error NotFound = Error.NotFound("catalog.uom.not_found", "La unidad de medida no existe.");

    public static readonly Error Unknown = Error.Validation("catalog.uom.unknown", "Esa unidad de medida no existe o está inactiva.");

    public static readonly Error CodeInvalid = Error.Validation(
        "catalog.uom.code_invalid", "El código de la unidad lleva hasta 20 letras minúsculas sin tilde, números o guiones bajos.");

    public static readonly Error NameInvalid = Error.Validation(
        "catalog.uom.name_invalid", "Escriba el nombre de la unidad, de hasta 60 caracteres.");

    public static readonly Error CategoryUnknown = Error.Validation("catalog.uom.category_unknown", "Esa categoría de unidades no existe.");

    public static readonly Error CodeTaken = Error.Conflict("catalog.uom.code_taken", "Ya hay una unidad de medida con ese código.");

    public static readonly Error FactorInvalid = Error.Validation(
        "catalog.uom.factor_invalid", "El factor debe ser mayor que cero, con hasta 10 decimales.");

    public static readonly Error DecimalsInvalid = Error.Validation(
        "catalog.uom.decimals_invalid", "Los decimales de la unidad deben estar entre 0 y 6.");

    public static readonly Error QuantityInvalid = Error.Validation(
        "catalog.uom.quantity_invalid", "La cantidad admite como máximo 6 decimales.");

    public static readonly Error QuantityNotConvertible = Error.Validation(
        "catalog.uom.quantity_not_convertible", "Esa cantidad no se puede expresar en la unidad base del producto.");
}
