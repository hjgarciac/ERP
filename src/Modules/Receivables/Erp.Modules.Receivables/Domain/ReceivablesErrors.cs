using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Domain;

/// <summary>Errores de cartera. Sus códigos son contrato público (la pantalla los traduce).</summary>
public static class ReceivablesErrors
{
    public static readonly Error ItemNotFound = Error.NotFound("receivables.item.not_found", "La partida de cartera no existe.");

    public static readonly Error PaymentNotFound = Error.NotFound("receivables.payment.not_found", "El recibo o comprobante de egreso no existe.");

    public static readonly Error ApplicationNotFound = Error.NotFound("receivables.application.not_found", "La aplicación no existe.");

    public static readonly Error BranchNotFound = Error.Validation("receivables.branch_not_found", "La sucursal no existe o está inactiva.");

    public static readonly Error CompanyNotFound = Error.NotFound("receivables.company_not_found", "La empresa no existe.");

    /// <summary>Con <c>role</c>: el tercero no existe, no está activo o no es cliente (recibos) o proveedor (egresos).</summary>
    public static readonly Error PartyInvalid = Error.Validation("receivables.party_invalid", "El tercero no es un cliente o proveedor activo.");

    public static readonly Error CurrencyUnknown = Error.Validation("receivables.currency_unknown", "La moneda no existe.");

    /// <summary>Con <c>line</c> y <c>method</c>.</summary>
    public static readonly Error MethodInvalid = Error.Validation("receivables.payment.method_invalid", "El medio de pago no existe.");

    /// <summary>Con <c>line</c>: el importe no es positivo o tiene más decimales que la moneda.</summary>
    public static readonly Error AmountInvalid = Error.Validation(
        "receivables.payment.amount_invalid", "El importe debe ser positivo y con los decimales de la moneda.");

    public static readonly Error NoLines = Error.Validation("receivables.payment.no_lines", "Indique al menos un medio de pago.");

    /// <summary>Con <c>expected</c> y <c>received</c>: lo que se cobra al emitir salda el documento, ni más ni menos.</summary>
    public static readonly Error TotalMismatch = Error.Validation(
        "receivables.payment.total_mismatch", "Lo recibido debe sumar exactamente lo que se cobra.");

    /// <summary>Con <c>item</c>: la partida no es del mismo tercero, lado o empresa, o está anulada.</summary>
    public static readonly Error ItemMismatch = Error.Validation(
        "receivables.application.item_mismatch", "La partida no es del mismo tercero, lado y empresa, o está anulada.");

    /// <summary>Con <c>item</c>: no es un cargo (factura, nota débito) o no es un abono (pago, nota crédito).</summary>
    public static readonly Error NatureMismatch = Error.Validation(
        "receivables.application.nature_mismatch", "Un abono (pago, anticipo, nota crédito) solo se aplica a un cargo (factura, nota débito).");

    /// <summary>Con <c>item</c>, <c>balance</c> y <c>requested</c>.</summary>
    public static readonly Error ExceedsBalance = Error.Conflict(
        "receivables.application.exceeds_balance", "El importe supera el saldo pendiente de la partida.");

    /// <summary>Con <c>available</c> y <c>requested</c>, en la moneda del abono.</summary>
    public static readonly Error ExceedsCredit = Error.Conflict(
        "receivables.application.exceeds_credit", "Lo que se aplica supera el saldo a favor disponible.");

    public static readonly Error AmountRequired = Error.Validation(
        "receivables.application.amount_required", "Indique cuánto se aplica (en la moneda de la factura o del abono).");

    public static readonly Error AlreadyReversed = Error.Conflict("receivables.application.already_reversed", "La aplicación ya se desaplicó.");

    /// <summary>La aplicación la hizo el sistema (una nota crédito a su factura): se deshace anulando la nota.</summary>
    public static readonly Error AutomaticApplication = Error.Conflict(
        "receivables.application.automatic", "La aplicación de una nota a su factura se deshace anulando la nota.");

    /// <summary>Con <c>applications</c>: ids de las aplicaciones vigentes.</summary>
    public static readonly Error HasApplications = Error.Conflict(
        "receivables.item.has_applications", "La partida tiene pagos aplicados: desaplíquelos antes.");

    public static readonly Error DuplicateItem = Error.Conflict("receivables.item.duplicated", "El documento ya tiene su partida en cartera.");

    /// <summary>Con <c>date</c>: ya hay una revaluación vigente de la empresa en esa fecha.</summary>
    public static readonly Error RevaluationExists = Error.Conflict(
        "receivables.revaluation.exists", "Ya hay una revaluación de la empresa a esa fecha.");

    public static readonly Error RevaluationNotFound = Error.NotFound("receivables.revaluation.not_found", "La revaluación no existe.");

    public static readonly Error WithholdingNotFound = Error.NotFound("receivables.withholding.not_found", "El comprobante de retención no existe.");

    /// <summary>Con <c>taxCode</c>: el país de la empresa no documenta esa retención con comprobante.</summary>
    public static readonly Error WithholdingTaxInvalid = Error.Validation(
        "receivables.withholding.tax_invalid", "La empresa no recibe comprobantes de esa retención.");

    public static readonly Error WithholdingDateInvalid = Error.Validation(
        "receivables.withholding.date_invalid", "La fecha del comprobante no puede ser posterior a hoy.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error WithholdingAmountInvalid = Error.Validation(
        "receivables.withholding.amount_invalid",
        "Lo retenido debe ser positivo, no superar la base y llevar los decimales de la moneda de la empresa.");

    /// <summary>Con <c>number</c>: el cliente ya tiene otro vigente de esa retención con ese número.</summary>
    public static readonly Error WithholdingNumberTaken = Error.Conflict(
        "receivables.withholding.number_taken", "Ya está registrado un comprobante de ese cliente con ese número.");

    public static readonly Error WithholdingVoided = Error.Conflict("receivables.withholding.voided", "El comprobante ya está anulado.");

    public static readonly Error RegisterNotFound = Error.NotFound("receivables.cash_register.not_found", "La caja no existe.");

    public static readonly Error RegisterInvalid = Error.Validation(
        "receivables.cash_register.invalid", "La caja necesita un código y un nombre, dentro del largo permitido.");

    public static readonly Error RegisterCodeTaken = Error.Conflict(
        "receivables.cash_register.code_taken", "Ya hay una caja con ese código en la sucursal.");

    public static readonly Error RegisterInactive = Error.Conflict("receivables.cash_register.inactive", "La caja está inactiva.");

    /// <summary>No se desactiva una caja con un turno abierto.</summary>
    public static readonly Error RegisterInUse = Error.Conflict(
        "receivables.cash_register.in_use", "La caja tiene un turno abierto: ciérrelo antes de desactivarla.");

    /// <summary>Otra persona ya abrió esa caja.</summary>
    public static readonly Error RegisterBusy = Error.Conflict("receivables.cash_session.register_busy", "La caja ya tiene un turno abierto.");

    /// <summary>Quien abre ya tiene un turno en otra caja (o en esta).</summary>
    public static readonly Error CashierBusy = Error.Conflict("receivables.cash_session.cashier_busy", "Ya tiene un turno de caja abierto.");

    /// <summary>También el de otra persona, para quien solo puede operar el suyo.</summary>
    public static readonly Error SessionNotFound = Error.NotFound("receivables.cash_session.not_found", "El turno de caja no existe.");

    public static readonly Error SessionClosed = Error.Conflict("receivables.cash_session.closed", "El turno de caja ya se cerró.");

    /// <summary>La sucursal exige un turno propio abierto en ella para cobrar en efectivo.</summary>
    public static readonly Error SessionRequired = Error.Conflict(
        "receivables.cash_session.required", "Para cobrar en efectivo debe tener un turno de caja abierto en la sucursal.");

    public static readonly Error SessionNotPending = Error.Conflict(
        "receivables.cash_session.not_pending", "El turno no tiene una diferencia pendiente de revisar.");

    /// <summary>Regla fija: ni un administrador revisa la diferencia de la que responde.</summary>
    public static readonly Error SessionReviewOwn = Error.Conflict(
        "receivables.cash_session.review_own", "La diferencia de un turno la revisa una persona distinta de quien lo cerró.");

    /// <summary>Con <c>currencies</c>: tuvieron movimiento y no se contaron. No dice cuánto debería haber.</summary>
    public static readonly Error CashCountMissing = Error.Validation(
        "receivables.cash.count_missing", "Falta contar monedas que se movieron en el turno (ponga 0 si no hay).");

    /// <summary>Con <c>currency</c>.</summary>
    public static readonly Error CashAmountInvalid = Error.Validation(
        "receivables.cash.amount_invalid", "El importe debe ser positivo y con los decimales de la moneda.");

    /// <summary>Con <c>currency</c>: la base se declara una vez por moneda.</summary>
    public static readonly Error CashCurrencyRepeated = Error.Validation("receivables.cash.currency_repeated", "La moneda está repetida.");

    /// <summary>Con <c>concept</c>: no existe o no corresponde a una entrada o a una salida.</summary>
    public static readonly Error CashConceptInvalid = Error.Validation(
        "receivables.cash.concept_invalid", "El concepto no corresponde a ese movimiento de caja.");

    public static readonly Error CashNoteRequired = Error.Validation(
        "receivables.cash.note_required", "Explique el movimiento de caja, dentro del largo permitido.");

    public static readonly Error DateRangeInvalid = Error.Validation(
        "receivables.date_range_invalid", "La fecha desde no puede ser posterior a la fecha hasta.");

    /// <summary>Con <c>days</c>: el rango de la exportación es demasiado largo.</summary>
    public static readonly Error RangeTooLong = Error.Validation("receivables.export.range_too_long", "El periodo a exportar es demasiado largo.");

    public static readonly Error LayoutNotFound = Error.NotFound("receivables.export.layout_not_found", "El formato de exportación no existe.");

    /// <summary>Con <c>field</c>: la columna pide un dato que no existe.</summary>
    public static readonly Error LayoutFieldUnknown = Error.Validation(
        "receivables.export.field_unknown", "El formato tiene una columna con un dato que no existe.");

    /// <summary>Con <c>categories</c>: categorías de movimientos sin cuenta en el formato.</summary>
    public static readonly Error UnmappedCategories = Error.Validation(
        "receivables.export.unmapped_categories", "Hay movimientos de categorías sin cuenta en el formato de exportación.");
}
