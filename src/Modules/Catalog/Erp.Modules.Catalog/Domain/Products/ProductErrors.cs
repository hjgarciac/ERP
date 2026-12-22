using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Products;

/// <summary>Errores de los productos; sus códigos son contrato público.</summary>
public static class ProductErrors
{
    public const int SkuMaxLength = 64;
    public const int NameMaxLength = 200;

    public static readonly Error NotFound = Error.NotFound("catalog.product.not_found", "El producto no existe.");

    public static readonly Error SkuRequired =
        Error.Validation("catalog.product.sku_required", "El SKU es obligatorio.");

    public static readonly Error SkuTooLong =
        Error.Validation("catalog.product.sku_too_long", $"El SKU admite como máximo {SkuMaxLength} caracteres.");

    public static readonly Error SkuTaken = Error.Conflict("catalog.product.sku_taken", "Ya hay un producto o una variante con ese SKU.");

    public static readonly Error NameRequired =
        Error.Validation("catalog.product.name_required", "El nombre es obligatorio.");

    public static readonly Error NameTooLong =
        Error.Validation("catalog.product.name_too_long", $"El nombre admite como máximo {NameMaxLength} caracteres.");

    public static readonly Error CategoryNotFound = Error.Validation(
        "catalog.product.category_not_found", "La categoría no existe o está inactiva.");

    public static readonly Error WithholdingCategoryUnknown = Error.Validation(
        "catalog.product.withholding_category_unknown", "Ningún paquete de localización define ese concepto de retención.");

    public static readonly Error TaxCategoryUnknown = Error.Validation(
        "catalog.product.tax_category_unknown", "Ningún paquete de localización define esa categoría fiscal.");

    public static readonly Error TrackingNotAllowed = Error.Validation(
        "catalog.product.tracking_not_allowed", "Solo un producto inventariable puede llevar lotes, series o vencimiento, o ser pesable.");

    public static readonly Error ExpiryNeedsLots = Error.Validation(
        "catalog.product.expiry_needs_lots", "El vencimiento se lleva por lote: active también los lotes.");

    public static readonly Error SerialsNeedWholeUnits = Error.Validation(
        "catalog.product.serials_need_whole_units", "Las series exigen una unidad base que no se pueda partir.");

    public static readonly Error WeighableNeedsWeight = Error.Validation(
        "catalog.product.weighable_needs_weight", "La unidad base de un producto pesable debe ser de peso.");

    public static readonly Error CostingNotAvailable = Error.Validation(
        "catalog.product.costing_not_available", "Por ahora solo se puede costear por promedio.");

    public static readonly Error TrackingHasStock = Error.Conflict(
        "catalog.product.tracking_has_stock", "No se pueden cambiar los lotes, las series ni el vencimiento mientras haya existencias.");

    /// <summary>Lo que una variante toma de su producto principal.</summary>
    public static readonly Error InheritedFromParent = Error.Conflict(
        "catalog.product.inherited_from_parent", "Las variantes heredan estos datos: cámbielos en el producto principal.");
}

/// <summary>Errores de lo que cuelga de un producto.</summary>
public static class ProductPartErrors
{
    public static readonly Error UnitNotInProduct = Error.Validation(
        "catalog.product_uom.not_in_product", "El producto no usa esa unidad de medida.");

    public static readonly Error UnitIsBase = Error.Validation(
        "catalog.product_uom.is_base", "Esa ya es la unidad base del producto.");

    public static readonly Error UnitFactorRequired = Error.Validation(
        "catalog.product_uom.factor_required", "Indique cuántas unidades base contiene.");

    public static readonly Error UnitFactorFixed = Error.Validation(
        "catalog.product_uom.factor_fixed", "Entre esas dos unidades la equivalencia es fija: deje el factor vacío.");

    public static readonly Error UnitFactorLosesPrecision = Error.Validation(
        "catalog.product_uom.factor_loses_precision",
        "Con ese factor las cantidades no se podrían expresar en la unidad base. Elija como base la unidad más pequeña.");

    public static readonly Error UnitUseRequired = Error.Validation(
        "catalog.product_uom.use_required", "Marque al menos un uso: compra, venta o existencias.");

    public static readonly Error BarcodeInvalid = Error.Validation(
        "catalog.barcode.invalid", "El código de barras lleva hasta 64 letras sin tilde, números y signos, sin espacios.");

    public static readonly Error BarcodeTaken = Error.Conflict("catalog.barcode.taken", "Ese código de barras ya es de otro producto o unidad.");

    public static readonly Error BarcodeNotFound = Error.NotFound("catalog.barcode.not_found", "Ningún producto tiene ese código de barras.");

    public static readonly Error VariantNotFound = Error.NotFound("catalog.variant.not_found", "La variante no existe.");

    public static readonly Error VariantsNotAllowed = Error.Validation(
        "catalog.variant.not_allowed", "Ni un kit ni una variante pueden tener variantes.");

    public static readonly Error VariantsHaveStock = Error.Conflict(
        "catalog.variant.product_has_stock", "Un producto con existencias no puede empezar a tener variantes.");

    public static readonly Error VariantsInKit = Error.Conflict(
        "catalog.variant.product_in_kit", "Un producto que es componente de un kit no puede empezar a tener variantes.");

    public static readonly Error AttributesInvalid = Error.Validation(
        "catalog.variant.attributes_invalid", "Indique entre 1 y 5 atributos distintos, con un nombre y un valor de hasta 40 caracteres.");

    public static readonly Error AttributesDiffer = Error.Validation(
        "catalog.variant.attributes_differ", "Todas las variantes de un producto llevan los mismos atributos.");

    public static readonly Error CombinationTaken = Error.Conflict(
        "catalog.variant.combination_taken", "Ya hay una variante con esa combinación de atributos.");

    public static readonly Error NotAKit = Error.Validation("catalog.kit.not_a_kit", "Solo un kit tiene componentes.");

    public static readonly Error ComponentInvalid = Error.Validation(
        "catalog.kit.component_invalid", "El componente debe ser un producto activo, que no sea un kit ni tenga variantes.");

    public static readonly Error ComponentQuantityInvalid = Error.Validation(
        "catalog.kit.quantity_invalid", "La cantidad del componente debe ser mayor que cero, con hasta 6 decimales.");

    public static readonly Error ComponentNotFound = Error.NotFound("catalog.kit.component_not_found", "El kit no tiene ese componente.");

    public static readonly Error CategoryNotFound = Error.NotFound("catalog.category.not_found", "La categoría no existe.");

    public static readonly Error CategoryNameInvalid = Error.Validation(
        "catalog.category.name_invalid", "Escriba el nombre de la categoría, de hasta 100 caracteres.");

    public static readonly Error CategoryNameTaken = Error.Conflict("catalog.category.name_taken", "Ya hay una categoría con ese nombre.");
}
