using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Domain;

/// <summary>Errores de los documentos propios de inventario (ajustes, conteos, transferencias, periodos). Sus códigos son contrato público.</summary>
public static class InventoryDocumentErrors
{
    public static readonly Error StockLevelNotFound = Error.NotFound(
        "inventory.stock_level.not_found", "El producto no tiene mínimo ni máximo en ese almacén.");

    public static readonly Error StockLevelInvalid = Error.Validation(
        "inventory.stock_level.invalid", "El mínimo no puede ser negativo y el máximo debe ser mayor que cero y no menor que el mínimo.");

    public static readonly Error OpeningBalancesLocked = Error.Conflict(
        "inventory.opening_balance.locked", "La empresa ya tiene documentos: los saldos iniciales están bloqueados.");

    public static readonly Error OpeningBalanceWarehouseAmbiguous = Error.Validation(
        "inventory.opening_balance.warehouse_ambiguous", "Hay varios almacenes con ese código: indique la sucursal.");

    public static readonly Error AdjustmentNotFound = Error.NotFound("inventory.adjustment.not_found", "El ajuste no existe.");

    public static readonly Error AdjustmentNotPending = Error.Conflict(
        "inventory.adjustment.not_pending", "El ajuste ya no está pendiente de aprobación.");

    public static readonly Error AdjustmentReasonInvalid = Error.Validation(
        "inventory.adjustment.reason_invalid", "Indique uno de los motivos de ajuste.");

    /// <summary>Una línea sin cantidad, o con costo en una salida.</summary>
    public static readonly Error AdjustmentLineInvalid = Error.Validation(
        "inventory.adjustment.line_invalid", "Cada línea necesita una cantidad distinta de cero; el costo solo va en las entradas.");

    public static readonly Error RejectionReasonRequired = Error.Validation(
        "inventory.adjustment.rejection_reason_required", "Indique por qué se rechaza (máximo 500 caracteres).");

    public static readonly Error CountNotFound = Error.NotFound("inventory.count.not_found", "El conteo no existe.");

    /// <summary>Con <c>status</c>, el estado en que está.</summary>
    public static readonly Error CountStatusInvalid = Error.Conflict(
        "inventory.count.status_invalid", "El conteo no está en un estado que permita esta acción.");

    /// <summary>Con <c>sku</c>: fuera de la ubicación o la categoría del conteo, o con series.</summary>
    public static readonly Error CountProductOutOfScope = Error.Validation(
        "inventory.count.product_out_of_scope", "El producto no hace parte de este conteo.");

    public static readonly Error CountEmpty = Error.Validation(
        "inventory.count.empty", "No hay existencias que contar con esos filtros.");

    /// <summary>Con <c>barcode</c>.</summary>
    public static readonly Error BarcodeNotFound = Error.NotFound("inventory.count.barcode_not_found", "Ningún producto tiene ese código de barras.");

    public static readonly Error CountQuantityInvalid = Error.Validation(
        "inventory.count.quantity_invalid", "La cantidad contada no puede ser negativa.");

    public static readonly Error TransferNotFound = Error.NotFound("inventory.transfer.not_found", "La transferencia no existe.");

    /// <summary>La empresa no tiene almacén de tránsito, o tiene varios y no se indicó cuál.</summary>
    public static readonly Error TransitWarehouseRequired = Error.Validation(
        "inventory.transfer.transit_warehouse_required", "Indique el almacén de tránsito de la empresa.");

    public static readonly Error TransitWarehouseInvalid = Error.Validation(
        "inventory.transfer.transit_warehouse_invalid", "El almacén de tránsito no es de tránsito o es de otra empresa.");

    public static readonly Error TransferDifferentCompany = Error.Validation(
        "inventory.transfer.different_company", "El origen y el destino deben ser de la misma empresa.");

    public static readonly Error TransferSameWarehouse = Error.Validation(
        "inventory.transfer.same_warehouse", "El origen y el destino son el mismo almacén.");

    /// <summary>Con <c>sku</c>. Las series viajan con una transferencia inmediata.</summary>
    public static readonly Error TransferSerialsNotSupported = Error.Validation(
        "inventory.transfer.serials_not_supported", "Los productos con serie no se pueden despachar en tránsito.");

    /// <summary>Con <c>status</c>.</summary>
    public static readonly Error TransferStatusInvalid = Error.Conflict(
        "inventory.transfer.status_invalid", "La transferencia no está en un estado que permita esta acción.");

    /// <summary>Con <c>line</c> y <c>pending</c>.</summary>
    public static readonly Error TransferOverReceipt = Error.Validation(
        "inventory.transfer.over_receipt", "Se recibe más de lo que falta por llegar.");

    public static readonly Error TransferLineNotFound = Error.Validation(
        "inventory.transfer.line_not_found", "La línea no es de esta transferencia.");

    public static readonly Error ReceiptBeforeDispatch = Error.Validation(
        "inventory.transfer.receipt_before_dispatch", "La recepción no puede tener fecha anterior al despacho.");

    /// <summary>Todo llegó: no hay faltante que cerrar.</summary>
    public static readonly Error TransferNothingPending = Error.Conflict(
        "inventory.transfer.nothing_pending", "No queda nada por llegar.");

    public static readonly Error PeriodInvalid = Error.Validation(
        "inventory.period.invalid", "Indique un mes ya terminado.");

    /// <summary>Con <c>expected</c>, el mes que sigue al último cerrado.</summary>
    public static readonly Error PeriodOutOfOrder = Error.Conflict(
        "inventory.period.out_of_order", "Los periodos se cierran en orden: primero el siguiente al último cerrado.");

    public static readonly Error PeriodAlreadyClosed = Error.Conflict("inventory.period.already_closed", "El periodo ya está cerrado.");

    /// <summary>Solo se reabre el último cerrado.</summary>
    public static readonly Error PeriodNotLastClosed = Error.Conflict(
        "inventory.period.not_last_closed", "Solo se puede reabrir el último periodo cerrado.");

    public static readonly Error PeriodNotFound = Error.NotFound("inventory.period.not_found", "Ese periodo no está cerrado.");

    public static readonly Error ReopenReasonRequired = Error.Validation(
        "inventory.period.reopen_reason_required", "Indique por qué se reabre (máximo 500 caracteres).");

    /// <summary>Quedan recálculos de costo con fecha en el periodo: el cierre congelaría valores que van a cambiar.</summary>
    public static readonly Error RecalculationPending = Error.Conflict(
        "inventory.period.recalculation_pending", "Hay recálculos de costo pendientes en el periodo. Inténtelo cuando terminen.");

    /// <summary>Con <c>pending</c>, cuántos ajustes, conteos o transferencias de la empresa siguen abiertos con fecha en el periodo.</summary>
    public static readonly Error DocumentsOpen = Error.Conflict(
        "inventory.period.documents_open", "Hay ajustes pendientes de aprobación con fecha en el periodo.");

    public static readonly Error AlertNotFound = Error.NotFound("inventory.alert.not_found", "La alerta no existe.");

    public static readonly Error NotesTooLong = Error.Validation("inventory.notes_too_long", "Las notas admiten máximo 500 caracteres.");
}
