using Erp.BuildingBlocks.Parameters;

namespace Erp.Modules.Inventory.Application;

/// <summary>Parámetros del módulo, por empresa.</summary>
internal static class InventoryParameters
{
    public const string CompanyScope = "company";
    public const string WarehouseScope = "warehouse";

    /// <summary>
    /// Dónde se promedia el costo: en toda la empresa (por defecto) o en cada almacén. Cambiarlo con movimientos ya registrados
    /// empieza llaves nuevas: hágalo al comenzar o tras un cierre.
    /// </summary>
    public static readonly Parameter<string> CostingScope =
        ParameterDefinition.Choice("inventory.costing.scope", CompanyScope, ParameterLevel.Company, CompanyScope, WarehouseScope);

    /// <summary>Si los ajustes esperan a que alguien con <c>inventory.adjustment.approve</c> los apruebe.</summary>
    public static readonly Parameter<bool> AdjustmentApproval =
        ParameterDefinition.Boolean("inventory.adjustments.approval_required", false, ParameterLevel.Company);

    /// <summary>Días hacia atrás que admite una fecha contable; 0 = sin límite (solo el cierre de periodo).</summary>
    public static readonly Parameter<int> MaxBackdateDays =
        ParameterDefinition.WholeNumber("inventory.movements.max_backdate_days", 0, ParameterLevel.Company, 0, 3650);

    /// <summary>
    /// Si los saldos iniciales se bloquean cuando la empresa registra su primer documento real (una venta, un ajuste...): desde
    /// ahí, lo que falte se corrige con un ajuste.
    /// </summary>
    public static readonly Parameter<bool> LockOpeningBalances =
        ParameterDefinition.Boolean("inventory.opening_balances.lock_after_first_document", true, ParameterLevel.Company);

    public static readonly ParameterDefinition[] All = [CostingScope, AdjustmentApproval, MaxBackdateDays, LockOpeningBalances];
}
