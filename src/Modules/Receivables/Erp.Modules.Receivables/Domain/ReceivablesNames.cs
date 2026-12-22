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

    public const string Revaluation = "receivables.revaluation";
    public const string RevaluationReversal = "receivables.revaluation_reversal";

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

    public static string Party(LedgerSide side) => side == LedgerSide.Payable ? Supplier : Customer;

    /// <summary>Caja o banco de un medio de pago: <c>treasury.{medio}.{moneda}</c>.</summary>
    public static string Treasury(string method, string currency) => $"treasury.{method}.{currency.ToLowerInvariant()}";

    /// <summary>Impuesto sobre pagos que definió un paquete de país: <c>payment_tax.{código}</c>.</summary>
    public static string PaymentTax(string code) => "payment_tax." + Erp.BuildingBlocks.Accounting.AccountingCategories.Segment(code);
}
