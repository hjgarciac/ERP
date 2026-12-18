using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Domain;

/// <summary>Errores de ventas. Sus códigos son contrato público (la pantalla los traduce).</summary>
public static class SalesErrors
{
    public static readonly Error NotFound = Error.NotFound("sales.document.not_found", "El documento de venta no existe.");

    public static readonly Error TypeInvalid = Error.Validation("sales.document.type_invalid", "Indique cotización, pedido o factura.");

    public static readonly Error BranchNotFound = Error.Validation("sales.branch_not_found", "La sucursal no existe o está inactiva.");

    /// <summary>El tercero no existe, no está activo o no es cliente.</summary>
    public static readonly Error CustomerInvalid = Error.Validation("sales.customer_invalid", "El tercero no es un cliente activo.");

    public static readonly Error SalespersonInvalid = Error.Validation(
        "sales.salesperson_invalid", "El vendedor no existe, no está activo o no tiene el papel de vendedor.");

    public static readonly Error PaymentTermsInvalid = Error.Validation(
        "sales.payment_terms_invalid",
        "Condición de pago inválida: contado, crédito de 1 a 365 días, o de 2 a 60 cuotas cada 1 a 365 días.");

    public static readonly Error GlobalDiscountInvalid = Error.Validation(
        "sales.global_discount_invalid", "El descuento global debe estar entre 0 % y 100 %, con máximo 6 decimales.");

    public static readonly Error ValidityInvalid = Error.Validation(
        "sales.validity_invalid", "La vigencia no puede ser anterior a la fecha del documento.");

    public static readonly Error ReferenceCurrencyInvalid = Error.Validation(
        "sales.reference_currency_invalid", "La moneda de referencia debe ser distinta de la del documento y existir.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error ProductInvalid = Error.Validation(
        "sales.line.product_invalid", "El producto no existe, está inactivo o solo agrupa variantes.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error WarehouseRequired = Error.Validation(
        "sales.line.warehouse_required", "Indique de qué almacén sale el producto.");

    /// <summary>Con <c>line</c>: el almacén es de otra empresa, de tránsito o está inactivo.</summary>
    public static readonly Error WarehouseInvalid = Error.Validation(
        "sales.line.warehouse_invalid", "El almacén no es de esta empresa, es de tránsito o está inactivo.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error PriceOverrideDenied = new(
        "sales.line.price_override_denied", "No tiene permiso para cambiar el precio de la lista.", ErrorType.Forbidden);

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error KitEmpty = Error.Validation("sales.kit.empty", "El kit no tiene componentes.");

    /// <summary>Con <c>line</c>: para prorratear por precio de lista, cada componente necesita uno.</summary>
    public static readonly Error KitComponentPriceMissing = Error.Validation(
        "sales.kit.component_price_missing", "Un componente del kit no tiene precio en la lista para prorratear.");

    public static readonly Error QuoteExpired = Error.Conflict("sales.quote.expired", "La cotización ya venció.");

    public static readonly Error SourceInvalid = Error.Validation(
        "sales.source_invalid", "El documento de origen no es del tipo esperado, no está emitido o está anulado.");

    public static readonly Error OrderInvoiced = Error.Conflict(
        "sales.order.invoiced", "El pedido ya tiene facturas emitidas: no se puede anular. Corrige las facturas con otro documento.");

    public static readonly Error NothingPending = Error.Conflict("sales.nothing_pending", "No queda nada pendiente en el documento de origen.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error SourceLineInvalid = Error.Validation(
        "sales.source_line_invalid", "La línea no es del documento de origen o la cantidad no es válida.");

    /// <summary>Con <c>required</c> (porcentaje efectivo).</summary>
    public static readonly Error DiscountApprovalRequired = Error.Conflict(
        "sales.discount.approval_required", "El descuento supera el límite de su rol: necesita aprobación.");

    /// <summary>Con <c>available</c>, <c>requested</c> y <c>currency</c>.</summary>
    public static readonly Error CreditExceeded = Error.Conflict(
        "sales.credit.exceeded", "El documento supera el crédito disponible del cliente.");

    /// <summary>Con <c>available</c>, <c>requested</c> y <c>currency</c>.</summary>
    public static readonly Error CreditApprovalRequired = Error.Conflict(
        "sales.credit.approval_required", "El documento supera el crédito disponible del cliente: necesita aprobación.");

    public static readonly Error ApprovalNotFound = Error.NotFound("sales.approval.not_found", "La solicitud de aprobación no existe.");

    public static readonly Error ApprovalNotPending = Error.Conflict(
        "sales.approval.not_pending", "La solicitud ya se aprobó o se rechazó.");

    /// <summary>No hay nada que aprobar: el usuario ya puede emitir.</summary>
    public static readonly Error ApprovalNotNeeded = Error.Conflict(
        "sales.approval.not_needed", "El documento no necesita esa aprobación.");

    public static readonly Error ApprovalKindInvalid = Error.Validation("sales.approval.kind_invalid", "Indique descuento o crédito.");

    public static readonly Error LinesLocked = Error.Conflict(
        "sales.lines_locked", "Las líneas de un documento que viene de otro no se reemplazan: cree uno nuevo desde el origen.");

    public static readonly Error NoteTooLong = Error.Validation("sales.note_too_long", "La nota admite máximo 500 caracteres.");
}
