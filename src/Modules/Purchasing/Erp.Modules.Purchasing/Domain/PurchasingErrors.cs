using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Domain;

/// <summary>Errores de compras. Sus códigos son contrato público (la pantalla los traduce).</summary>
public static class PurchasingErrors
{
    public static readonly Error NotFound = Error.NotFound("purchasing.document.not_found", "El documento de compra no existe.");

    /// <summary>En las listas: la fecha desde es posterior a la fecha hasta.</summary>
    public static readonly Error DateRangeInvalid = Error.Validation(
        "purchasing.list.date_range_invalid", "La fecha desde no puede ser posterior a la fecha hasta.");

    public static readonly Error ControlNumberInvalid = Error.Validation(
        "purchasing.control_number_invalid", "El número de control admite hasta 30 caracteres.");

    public static readonly Error BranchNotFound = Error.Validation("purchasing.branch_not_found", "La sucursal no existe o está inactiva.");

    /// <summary>El tercero no existe, no está activo, no es proveedor o es de otra empresa.</summary>
    public static readonly Error SupplierInvalid = Error.Validation("purchasing.supplier_invalid", "El tercero no es un proveedor activo.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error ProductInvalid = Error.Validation(
        "purchasing.line.product_invalid", "El producto no existe, está inactivo, solo agrupa variantes o es un kit.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error WarehouseRequired = Error.Validation(
        "purchasing.line.warehouse_required", "Indique a qué almacén entra el producto.");

    /// <summary>Con <c>line</c>: el almacén es de otra empresa, de tránsito o está inactivo.</summary>
    public static readonly Error WarehouseInvalid = Error.Validation(
        "purchasing.line.warehouse_invalid", "El almacén no es de esta empresa, es de tránsito o está inactivo.");

    /// <summary>Con <c>line</c>: en una orden, el precio es obligatorio.</summary>
    public static readonly Error PriceRequired = Error.Validation("purchasing.line.price_required", "Indique el precio pactado con el proveedor.");

    public static readonly Error SourceInvalid = Error.Validation(
        "purchasing.source_invalid", "El documento de origen no es del tipo esperado, no está emitido o está anulado o cerrado.");

    public static readonly Error SourcesMixed = Error.Validation(
        "purchasing.sources_mixed", "Las recepciones deben ser del mismo proveedor, sucursal y moneda.");

    public static readonly Error NothingPending = Error.Conflict("purchasing.nothing_pending", "No queda nada pendiente en el documento de origen.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error SourceLineInvalid = Error.Validation(
        "purchasing.source_line_invalid", "La línea no es del documento de origen o la cantidad no es válida.");

    /// <summary>Con <c>line</c>, <c>pending</c> y <c>requested</c>, en la unidad base.</summary>
    public static readonly Error ExceedsPending = Error.Conflict(
        "purchasing.line.exceeds_pending", "La cantidad supera lo pendiente de la línea de origen.");

    public static readonly Error LinesLocked = Error.Conflict(
        "purchasing.lines_locked", "Las líneas de un documento creado desde otro no se pueden cambiar.");

    /// <summary>La factura o el documento soporte de una recepción es de quien entregó, donde se recibió y en su moneda.</summary>
    public static readonly Error SourceHeaderLocked = Error.Conflict(
        "purchasing.source_header_locked", "El proveedor, la sucursal y la moneda de un documento creado desde recepciones no se pueden cambiar.");

    /// <summary>Con <c>documentId</c>, <c>amount</c> y <c>currency</c>: el borrador queda guardado para pedir la aprobación.</summary>
    public static readonly Error ApprovalRequired = Error.Conflict(
        "purchasing.order.approval_required", "Las reglas de compras piden aprobar esta orden antes de emitirla.");

    public static readonly Error ApprovalNotNeeded = Error.Conflict(
        "purchasing.approval.not_needed", "La orden no necesita aprobación con las reglas vigentes.");

    public static readonly Error ApprovalNotFound = Error.NotFound("purchasing.approval.not_found", "La solicitud de aprobación no existe.");

    public static readonly Error ApprovalNotPending = Error.Conflict("purchasing.approval.not_pending", "La solicitud ya fue decidida.");

    public static readonly Error NoteTooLong = Error.Validation("purchasing.note_too_long", "La nota no puede superar 500 caracteres.");

    /// <summary>Lo recibido ya entró al inventario: la orden se cierra, no se anula.</summary>
    public static readonly Error OrderReceived = Error.Conflict(
        "purchasing.order.received", "La orden ya tiene recepciones emitidas: ciérrela en lugar de anularla.");

    /// <summary>Con <c>line</c>: el producto lleva lotes.</summary>
    public static readonly Error LotRequired = Error.Validation("purchasing.receipt.lot_required", "Indique el lote del producto.");

    /// <summary>Con <c>line</c>: el producto controla vencimiento.</summary>
    public static readonly Error ExpiryRequired = Error.Validation("purchasing.receipt.expiry_required", "Indique el vencimiento del lote.");

    /// <summary>Con <c>line</c>, <c>expected</c> y <c>received</c>: una serie por unidad base, sin repetir.</summary>
    public static readonly Error SerialsInvalid = Error.Validation(
        "purchasing.receipt.serials_invalid", "Indique una serie distinta por cada unidad recibida.");

    /// <summary>Con <c>line</c>: lotes, vencimiento y series solo en productos que los llevan.</summary>
    public static readonly Error TrackingNotAllowed = Error.Validation(
        "purchasing.receipt.tracking_not_allowed", "El producto no lleva lotes, vencimiento o series.");

    public static readonly Error SupplierNumberRequired = Error.Validation(
        "purchasing.invoice.supplier_number_required", "Indique el número del documento del proveedor (máximo 60 caracteres).");

    /// <summary>Con <c>number</c>.</summary>
    public static readonly Error SupplierNumberDuplicated = Error.Conflict(
        "purchasing.invoice.supplier_number_duplicated", "Ya hay un documento emitido de ese proveedor con ese número.");

    /// <summary>
    /// Con <c>line</c>, <c>check</c> (<c>price</c> o <c>quantity</c>), <c>expected</c>, <c>actual</c>, <c>variance</c> y
    /// <c>tolerance</c> (porcentajes).
    /// </summary>
    public static readonly Error MatchFailed = Error.Conflict(
        "purchasing.invoice.match_failed", "La factura no concilia con la orden y la recepción dentro de las tolerancias.");

    public static readonly Error ReasonRequired = Error.Validation(
        "purchasing.reason_required", "Indique el motivo (máximo 500 caracteres).");

    /// <summary>Con <c>line</c>: las series no son de las recibidas en esa línea o ya se devolvieron.</summary>
    public static readonly Error ReturnSerialsInvalid = Error.Validation(
        "purchasing.return.serials_invalid", "Indique, por cada unidad, una serie recibida en esa línea que no se haya devuelto.");

    /// <summary>Con <c>code</c>: el código leído no es de ningún producto de la orden.</summary>
    public static readonly Error ScanNotInOrder = Error.NotFound(
        "purchasing.scan.not_in_order", "El código leído no corresponde a ningún producto de la orden.");
}
