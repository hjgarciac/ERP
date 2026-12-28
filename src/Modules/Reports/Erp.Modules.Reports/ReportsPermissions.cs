namespace Erp.Modules.Reports;

/// <summary>Permisos del módulo (contrato estable). Limitan los datos a las sucursales o almacenes donde se tengan.</summary>
public static class ReportsPermissions
{
    /// <summary>Ver el tablero; cada indicador exige además el permiso de su reporte.</summary>
    public const string DashboardRead = "reports.dashboard.read";

    public const string SalesRead = "reports.sales.read";

    public const string ReceivableRead = "reports.receivable.read";

    public const string PayableRead = "reports.payable.read";

    /// <summary>Existencias valorizadas, movimientos, rotación y reposición, por almacén.</summary>
    public const string InventoryRead = "reports.inventory.read";

    public const string FiscalRead = "reports.fiscal.read";

    /// <summary>Comisiones de todos los vendedores. El rol Vendedor no lo trae a propósito (ADR-0037).</summary>
    public const string CommissionRead = "reports.commission.read";
}
