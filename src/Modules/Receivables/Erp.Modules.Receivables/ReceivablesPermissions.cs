namespace Erp.Modules.Receivables;

/// <summary>Permisos del módulo (contrato estable con los roles guardados y la UI).</summary>
public static class ReceivablesPermissions
{
    /// <summary>Ver cartera por cobrar (saldos, partidas, antigüedad) de las sucursales donde se tiene.</summary>
    public const string ReceivableRead = "receivables.receivable.read";

    /// <summary>Ver cuentas por pagar.</summary>
    public const string PayableRead = "receivables.payable.read";

    public const string ReceiptRead = "receivables.receipt.read";

    /// <summary>Registrar recibos de caja y aplicarlos.</summary>
    public const string ReceiptCreate = "receivables.receipt.create";

    public const string DisbursementRead = "receivables.disbursement.read";

    /// <summary>Registrar comprobantes de egreso y aplicarlos.</summary>
    public const string DisbursementCreate = "receivables.disbursement.create";

    /// <summary>Aplicar saldos a favor (anticipos, notas crédito) a documentos y desaplicar.</summary>
    public const string ApplicationCreate = "receivables.application.create";

    /// <summary>Ver revaluaciones de saldos en moneda extranjera (por empresa).</summary>
    public const string RevaluationRead = "receivables.revaluation.read";

    /// <summary>Correr la revaluación de cierre (por empresa).</summary>
    public const string RevaluationCreate = "receivables.revaluation.create";

    /// <summary>Generar el archivo de movimientos contables de una empresa.</summary>
    public const string AccountingExport = "receivables.accounting.export";

    /// <summary>Configurar los formatos de exportación (columnas y cuentas).</summary>
    public const string AccountingConfigure = "receivables.accounting.configure";
}
