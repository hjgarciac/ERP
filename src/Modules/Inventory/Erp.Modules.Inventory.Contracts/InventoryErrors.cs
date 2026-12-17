using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Contracts;

/// <summary>
/// Por qué no se pudo mover o apartar mercancía. Sus códigos son contrato público. Los que dependen de una línea llevan su
/// número en <c>line</c> (desde 1) y, si se conoce el producto, su <c>sku</c>.
/// </summary>
public static class InventoryErrors
{
    /// <summary>Con <c>warehouse</c>, <c>unit</c> y las cantidades <c>available</c> y <c>requested</c> en esa unidad.</summary>
    public static readonly Error InsufficientStock = Error.Conflict("inventory.insufficient_stock", "No hay existencias suficientes.");

    public static readonly Error QuantityInvalid = Error.Validation("inventory.quantity_invalid", "La cantidad debe ser mayor que cero.");

    public static readonly Error UnitCostInvalid = Error.Validation(
        "inventory.unit_cost_invalid", "Las entradas necesitan un costo unitario, de cero o más y con máximo 8 decimales.");

    public static readonly Error PostingDateInFuture = Error.Validation(
        "inventory.posting_date_in_future", "La fecha contable no puede ser posterior a hoy.");

    public static readonly Error ProductNotFound = Error.NotFound("inventory.product_not_found", "El producto no existe.");

    /// <summary>Es un servicio, un kit o un producto que solo agrupa variantes.</summary>
    public static readonly Error ProductNotStockable = Error.Validation(
        "inventory.product_not_stockable", "Este producto no lleva existencias.");

    /// <summary>Cambió su control de lotes, series o variantes mientras se preparaba la operación. Volver a intentarlo basta.</summary>
    public static readonly Error ProductChanged = Error.Conflict(
        "inventory.product_changed", "El producto cambió mientras se registraba la operación. Inténtelo de nuevo.");

    public static readonly Error WarehouseNotFound = Error.NotFound("inventory.warehouse_not_found", "El almacén no existe.");

    /// <summary>De uno inactivo se puede sacar lo que quede, pero no meter ni reservar.</summary>
    public static readonly Error WarehouseInactive = Error.Validation("inventory.warehouse_inactive", "El almacén está inactivo.");

    public static readonly Error LocationNotFound = Error.NotFound(
        "inventory.location_not_found", "La ubicación no existe en ese almacén.");

    public static readonly Error LocationInactive = Error.Validation("inventory.location_inactive", "La ubicación está inactiva.");

    public static readonly Error TransferSamePlace = Error.Validation(
        "inventory.transfer_same_place", "El origen y el destino son el mismo lugar.");

    public static readonly Error LotRequired = Error.Validation(
        "inventory.lot.required", "Indique el lote (máximo 60 caracteres).");

    public static readonly Error LotNotAllowed = Error.Validation("inventory.lot.not_allowed", "El producto no lleva lotes.");

    /// <summary>Con <c>lot</c>.</summary>
    public static readonly Error LotNotFound = Error.NotFound("inventory.lot.not_found", "El lote no existe.");

    public static readonly Error LotExpiryRequired = Error.Validation(
        "inventory.lot.expiry_required", "Indique la fecha de vencimiento del lote.");

    public static readonly Error LotExpiryNotAllowed = Error.Validation(
        "inventory.lot.expiry_not_allowed", "El producto no controla vencimiento.");

    /// <summary>Con <c>lot</c> y <c>expiresOn</c>, la que ya tenía.</summary>
    public static readonly Error LotExpiryMismatch = Error.Conflict(
        "inventory.lot.expiry_mismatch", "El lote ya está registrado con otra fecha de vencimiento.");

    /// <summary>Con <c>expected</c>, cuántas hacen falta.</summary>
    public static readonly Error SerialsRequired = Error.Validation(
        "inventory.serial.required", "Indique una serie por cada unidad (máximo 60 caracteres cada una).");

    public static readonly Error SerialsNotAllowed = Error.Validation(
        "inventory.serial.not_allowed", "Esta operación no lleva números de serie.");

    /// <summary>Con <c>serial</c>. También si ya salió: solo una devolución o un ajuste la puede traer de vuelta.</summary>
    public static readonly Error SerialDuplicated = Error.Conflict(
        "inventory.serial.duplicated", "La serie ya está registrada para este producto.");

    /// <summary>Con <c>serial</c>.</summary>
    public static readonly Error SerialNotAvailable = Error.Conflict(
        "inventory.serial.not_available", "La serie no está en ese lugar.");

    public static readonly Error ReservationNotFound = Error.NotFound("inventory.reservation.not_found", "La reserva no existe.");

    /// <summary>Ya se despachó, se soltó o venció.</summary>
    public static readonly Error ReservationNotActive = Error.Conflict("inventory.reservation.not_active", "La reserva ya no está activa.");

    /// <summary>La reserva es de otro producto, lugar o lote.</summary>
    public static readonly Error ReservationMismatch = Error.Conflict(
        "inventory.reservation.mismatch", "La reserva no corresponde a lo que se despacha.");

    public static readonly Error ReservationExpiryInvalid = Error.Validation(
        "inventory.reservation.expiry_invalid", "El vencimiento de la reserva debe ser posterior a este momento.");

    /// <summary>
    /// La fecha contable cae en un periodo de inventario cerrado de la empresa. Con <c>closedThrough</c>, último día cerrado.
    /// Solo se registra si alguien con permiso reabre el periodo.
    /// </summary>
    public static readonly Error PeriodClosed = Error.Conflict(
        "inventory.period_closed", "La fecha contable está en un periodo de inventario cerrado.");

    /// <summary>Con <c>maxDays</c>, los días hacia atrás que admite la empresa (parámetro <c>inventory.movements.max_backdate_days</c>).</summary>
    public static readonly Error PostingDateTooOld = Error.Validation(
        "inventory.posting_date_too_old", "La fecha contable es más antigua de lo que admite la empresa.");
}
