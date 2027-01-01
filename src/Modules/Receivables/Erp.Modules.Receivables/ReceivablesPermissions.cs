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

    /// <summary>Ver los comprobantes de retención que entregan los clientes.</summary>
    public const string WithholdingRead = "receivables.withholding.read";

    /// <summary>Registrarlos: abonan las facturas sin que entre dinero.</summary>
    public const string WithholdingCreate = "receivables.withholding.create";

    public const string WithholdingVoid = "receivables.withholding.void";

    /// <summary>Ver revaluaciones de saldos en moneda extranjera (por empresa).</summary>
    public const string RevaluationRead = "receivables.revaluation.read";

    /// <summary>Correr la revaluación de cierre (por empresa).</summary>
    public const string RevaluationCreate = "receivables.revaluation.create";

    /// <summary>Generar el archivo de movimientos contables de una empresa.</summary>
    public const string AccountingExport = "receivables.accounting.export";

    /// <summary>Configurar los formatos de exportación (columnas y cuentas).</summary>
    public const string AccountingConfigure = "receivables.accounting.configure";

    /// <summary>Ver las cajas de las sucursales donde se tiene.</summary>
    public const string CashRegisterRead = "receivables.cash_register.read";

    /// <summary>Crear, renombrar y desactivar cajas.</summary>
    public const string CashRegisterManage = "receivables.cash_register.manage";

    /// <summary>Ver los turnos de todos los cajeros. El propio se ve sin este permiso.</summary>
    public const string CashSessionRead = "receivables.cash_session.read";

    /// <summary>Abrir un turno propio, registrar en él entradas y salidas de efectivo, contarlo y cerrarlo.</summary>
    public const string CashSessionOperate = "receivables.cash_session.operate";

    /// <summary>Revisar la diferencia de un turno que cerró otra persona.</summary>
    public const string CashSessionReview = "receivables.cash_session.review";
}
