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
