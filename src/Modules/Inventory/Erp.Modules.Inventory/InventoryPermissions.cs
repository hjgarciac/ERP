namespace Erp.Modules.Inventory;

/// <summary>Permisos del módulo (contrato estable con los roles guardados y la UI). Todos se dan por almacén salvo los de periodo.</summary>
public static class InventoryPermissions
{
    /// <summary>Existencias de los almacenes que alcance.</summary>
    public const string StockRead = "inventory.stock.read";

    /// <summary>Fijar el mínimo y el máximo de los productos en el almacén.</summary>
    public const string StockLevelManage = "inventory.stock_level.manage";

    /// <summary>Kardex valorizado, costos promedio y alertas de costo.</summary>
    public const string KardexRead = "inventory.kardex.read";

    /// <summary>Crear ajustes y ver los del almacén.</summary>
    public const string AdjustmentCreate = "inventory.adjustment.create";

    /// <summary>Aprobar o rechazar ajustes de otros.</summary>
    public const string AdjustmentApprove = "inventory.adjustment.approve";

    /// <summary>Generar hojas de conteo, conciliarlas y generar su ajuste.</summary>
    public const string CountManage = "inventory.count.manage";

    /// <summary>Capturar lo contado (también desde el móvil o el lector).</summary>
    public const string CountCapture = "inventory.count.capture";

    /// <summary>Despachar desde el almacén de origen.</summary>
    public const string TransferDispatch = "inventory.transfer.dispatch";

    /// <summary>Recibir en el almacén de destino y pedir el cierre del faltante.</summary>
    public const string TransferReceive = "inventory.transfer.receive";

    /// <summary>Cerrar periodos de inventario de una empresa.</summary>
    /// <summary>Cargar saldos iniciales desde un archivo (migración).</summary>
    public const string OpeningBalanceImport = "inventory.opening_balance.import";

    public const string PeriodClose = "inventory.period.close";

    /// <summary>Permiso especial: reabrir el último periodo cerrado. Queda en la auditoría y en la bitácora de seguridad.</summary>
    public const string PeriodReopen = "inventory.period.reopen";
}
