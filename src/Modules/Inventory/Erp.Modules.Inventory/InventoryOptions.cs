namespace Erp.Modules.Inventory;

/// <summary>Sección <c>Inventory</c> de la configuración.</summary>
public sealed class InventoryOptions
{
    public const string SectionName = "Inventory";

    public ReservationExpirySettings ReservationExpiry { get; set; } = new();

    public CostRecalculationSettings CostRecalculation { get; set; } = new();

    /// <summary>Trabajo que suelta las reservas vencidas.</summary>
    public sealed class ReservationExpirySettings
    {
        /// <summary>Solo en Erp.Worker.</summary>
        public bool Enabled { get; set; }

        public int IntervalSeconds { get; set; } = 60;
    }

    /// <summary>Trabajo que recalcula el costo promedio (documentos retroactivos, salidas sin existencias) y avisa de negativos.</summary>
    public sealed class CostRecalculationSettings
    {
        /// <summary>Solo en Erp.Worker.</summary>
        public bool Enabled { get; set; }

        public int IntervalSeconds { get; set; } = 30;
    }
}
