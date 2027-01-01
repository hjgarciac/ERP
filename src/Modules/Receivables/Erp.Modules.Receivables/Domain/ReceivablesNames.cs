using Erp.Modules.Receivables.Contracts;

namespace Erp.Modules.Receivables.Domain;

/// <summary>Recibo de caja (cobro a un cliente) o comprobante de egreso (pago a un proveedor).</summary>
public enum PaymentKind
{
    Receipt = 1,
    Disbursement = 2,
}

/// <summary>Medios de pago. Sus códigos son contrato público: las reglas de impuestos sobre pagos los usan.</summary>
public static class PaymentMethods
{
    public const string Cash = "cash";
    public const string Transfer = "transfer";
    public const string Card = "card";
    public const string Check = "check";
    public const string Other = "other";

    public static IReadOnlyList<string> All { get; } = [Cash, Transfer, Card, Check, Other];
}

/// <summary>Tipos de documento que numera cartera, códigos de lado y naturaleza, y conversiones.</summary>
public static class ReceivablesNames
{
    public const string Module = "receivables";

    public const string Receipt = "receivables.receipt";
    public const string Disbursement = "receivables.disbursement";

    /// <summary>Aplicación de un saldo a favor, sin recibo (para la exportación).</summary>
    public const string Application = "receivables.application";

    /// <summary>Comprobante de retención que entregó un cliente.</summary>
    public const string WithholdingReceived = "receivables.withholding_received";

    public const string Revaluation = "receivables.revaluation";
    public const string RevaluationReversal = "receivables.revaluation_reversal";

    /// <summary>Asiento de un movimiento de caja y el de las diferencias de un turno.</summary>
    public const string CashMovement = "receivables.cash_movement";
    public const string CashSession = "receivables.cash_session";

    public static string DocumentType(PaymentKind kind) => kind == PaymentKind.Receipt ? Receipt : Disbursement;

    public static LedgerSide SideOf(PaymentKind kind) => kind == PaymentKind.Receipt ? LedgerSide.Receivable : LedgerSide.Payable;

    public static string Write(LedgerSide side) => side == LedgerSide.Payable ? "payable" : "receivable";

    public static LedgerSide? ReadSide(string? side) => side switch
    {
        "receivable" => LedgerSide.Receivable,
        "payable" => LedgerSide.Payable,
        _ => null,
    };

    public static string Write(LedgerNature nature) => nature == LedgerNature.Credit ? "credit" : "charge";

    public static string Write(PaymentKind kind) => kind == PaymentKind.Disbursement ? "disbursement" : "receipt";

    public static string Write(CashMovementKind kind) => kind switch
    {
        CashMovementKind.In => "in",
        CashMovementKind.Out => "out",
        _ => "opening",
    };

    public static string Write(CashSessionStatus status) => status switch
    {
        CashSessionStatus.Open => "open",
        CashSessionStatus.PendingReview => "pending_review",
        CashSessionStatus.Reviewed => "reviewed",
        _ => "closed",
    };

    public static CashSessionStatus? ReadSessionStatus(string? status) => status switch
    {
        "open" => CashSessionStatus.Open,
        "closed" => CashSessionStatus.Closed,
        "pending_review" => CashSessionStatus.PendingReview,
        "reviewed" => CashSessionStatus.Reviewed,
        _ => null,
    };

    /// <summary>Sentido de un movimiento de caja que se puede registrar; la base (<c>opening</c>) solo se registra al abrir.</summary>
    public static CashMovementKind? ReadCashKind(string? kind) => kind switch
    {
        "in" => CashMovementKind.In,
        "out" => CashMovementKind.Out,
        _ => null,
    };
}

/// <summary>Categorías contables propias de cartera (se mapean a cuentas en el formato de exportación).</summary>
public static class ReceivablesCategories
{
    public const string Customer = "receivables.customer";
    public const string Supplier = "payables.supplier";
    public const string RealizedGain = "fx.realized.gain";
    public const string RealizedLoss = "fx.realized.loss";
    public const string UnrealizedGain = "fx.unrealized.gain";
    public const string UnrealizedLoss = "fx.unrealized.loss";

    /// <summary>Contrapartida de una entrada o salida de caja: <c>cash.in.{concepto}.{moneda}</c> o <c>cash.out.{concepto}.{moneda}</c>.</summary>
    public static string CashMovement(CashMovementKind kind, string concept, string currency) =>
        $"cash.{(kind == CashMovementKind.Out ? "out" : "in")}.{concept}.{currency.ToLowerInvariant()}";

    /// <summary>Sobrante (<c>cash.over.{moneda}</c>) o faltante (<c>cash.short.{moneda}</c>) de un arqueo.</summary>
    public static string CashDifference(decimal difference, string currency) =>
        $"cash.{(difference > 0 ? "over" : "short")}.{currency.ToLowerInvariant()}";

    public static string Party(LedgerSide side) => side == LedgerSide.Payable ? Supplier : Customer;

    /// <summary>Caja o banco de un medio de pago: <c>treasury.{medio}.{moneda}</c>.</summary>
    public static string Treasury(string method, string currency) => $"treasury.{method}.{currency.ToLowerInvariant()}";

    /// <summary>Lo que retuvo un cliente, a favor de la empresa: <c>withholding_received.{código}</c>.</summary>
    public static string WithholdingReceived(string code) =>
        "withholding_received." + Erp.BuildingBlocks.Accounting.AccountingCategories.Segment(code);

    /// <summary>Impuesto sobre pagos que definió un paquete de país: <c>payment_tax.{código}</c>.</summary>
    public static string PaymentTax(string code) => "payment_tax." + Erp.BuildingBlocks.Accounting.AccountingCategories.Segment(code);
}
