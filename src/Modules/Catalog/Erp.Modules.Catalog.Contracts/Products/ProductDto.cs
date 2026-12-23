namespace Erp.Modules.Catalog.Contracts.Products;

/// <summary>Vista pública de un producto para otros módulos. Una variante es un producto más, con su propio id y SKU.</summary>
/// <param name="ParentId">Producto del que es variante; <c>null</c> si no lo es.</param>
/// <param name="HasVariants">Solo agrupa variantes: se compra, vende y almacena cada una de ellas, no este.</param>
/// <param name="BaseUnit">Unidad en la que se llevan las existencias.</param>
/// <param name="TaxCategory">Clave que usan las reglas de impuestos; <c>null</c> = sin clasificar.</param>
/// <param name="IsActive">En una variante, también lo está su producto principal.</param>
/// <param name="CategoryId">Categoría; una variante tiene la de su producto principal.</param>
/// <param name="WithholdingCategory">Concepto de retención que usan las reglas de impuestos; <c>null</c> = sin clasificar.</param>
public sealed record ProductDto(
    Guid Id,
    string Sku,
    string Name,
    Guid? ParentId,
    bool HasVariants,
    ProductType Type,
    string BaseUnit,
    bool TracksLots,
    bool TracksSerials,
    bool TracksExpiry,
    bool IsWeighable,
    CostingMethod CostingMethod,
    string? TaxCategory,
    bool IsActive,
    Guid? CategoryId = null,
    string? WithholdingCategory = null)
{
    public StockTracking Tracking => new(TracksLots, TracksSerials, TracksExpiry, HasVariants);
}

/// <summary>Lo que no puede cambiar mientras el producto tenga existencias.</summary>
public sealed record StockTracking(bool TracksLots, bool TracksSerials, bool TracksExpiry, bool HasVariants);

/// <param name="Unit">Una de las del producto, aunque ya no se ofrezca.</param>
public sealed record ProductQuantity(Guid ProductId, decimal Quantity, string Unit);

/// <param name="Unit">Unidad que se vende con ese código: la misma referencia puede tener uno por unidad y otro por caja.</param>
public sealed record BarcodeMatch(Guid ProductId, string Unit);

public enum ProductType
{
    /// <summary>Lleva existencias.</summary>
    Stockable = 1,

    Service = 2,

    /// <summary>Se vende como uno y descuenta sus componentes.</summary>
    Kit = 3,
}

public enum CostingMethod
{
    /// <summary>Promedio ponderado.</summary>
    Average = 1,

    /// <summary>Primeras en entrar, primeras en salir. Aún no se puede elegir.</summary>
    Fifo = 2,
}

/// <summary>Lo que lleva cada unidad de un kit.</summary>
/// <param name="Quantity">Por kit, en <paramref name="Unit"/>.</param>
/// <param name="Unit">Una de las del componente.</param>
/// <param name="BaseQuantity">Por kit, en la unidad base del componente.</param>
public sealed record KitComponentDto(Guid ComponentId, decimal Quantity, string Unit, decimal BaseQuantity);
