using Erp.SharedKernel.Domain;

namespace Erp.Modules.Inventory.Domain;

/// <summary>
/// Costo promedio vigente de un producto en una empresa o, si su parámetro lo pide, en un almacén. Lo escribe el libro con
/// SQL, en la misma transacción que los movimientos; es <see cref="CostState"/> guardado.
/// </summary>
public sealed class ProductCost : TenantOwnedEntity<Guid>
{
    private ProductCost(Guid id)
        : base(id)
    {
    }

    public Guid ProductId { get; private set; }

    public Guid CompanyId { get; private set; }

    /// <summary><c>null</c> = el costo es de toda la empresa.</summary>
    public Guid? WarehouseId { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal Value { get; private set; }

    public decimal AverageCost { get; private set; }

    public decimal LastCost { get; private set; }

    /// <summary>Fecha contable más reciente ya valorada: una anterior es retroactiva y obliga a recalcular.</summary>
    public DateOnly? LastPostingDate { get; private set; }

    /// <summary>Fecha de la primera salida sin existencias que aún no se ha recosteado.</summary>
    public DateOnly? RecostFrom { get; private set; }
}

/// <summary>
/// Capa de costo para PEPS (primeras en entrar, primeras en salir). La tabla existe para que la fase 2 no cambie el libro; hoy
/// nadie la escribe porque el catálogo aún no deja elegir PEPS.
/// </summary>
public sealed class CostLayer : TenantOwnedEntity<Guid>
{
    private CostLayer(Guid id)
        : base(id)
    {
    }

    public Guid CostId { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>Entrada que la creó.</summary>
    public long MovementId { get; private set; }

    public DateOnly ReceivedOn { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal Remaining { get; private set; }

    public decimal UnitCost { get; private set; }
}

public enum RecalculationStatus
{
    Pending = 1,
    Done = 2,

    /// <summary>Agotó los reintentos; queda para revisión.</summary>
    Failed = 3,
}

/// <summary>Trabajo de recálculo de una llave de costo desde una fecha. Hay a lo sumo uno pendiente por llave: se acumulan.</summary>
public sealed class CostRecalculation : TenantOwnedEntity<Guid>
{
    private CostRecalculation(Guid id)
        : base(id)
    {
    }

    public Guid CostId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid CompanyId { get; private set; }

    public DateOnly FromDate { get; private set; }

    /// <summary><c>retroactive</c>, <c>negative_stock</c> o <c>transfer</c>.</summary>
    public string Reason { get; private set; } = string.Empty;

    public RecalculationStatus Status { get; private set; }

    public int Attempts { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    /// <summary>Movimientos cuyo valor cambió.</summary>
    public int? Revalued { get; private set; }
}

/// <summary>
/// Nuevo valor de un movimiento tras un recálculo. El libro no cambia: el valor vigente es el de la última revaloración, o el
/// suyo si no tiene. La historia queda completa.
/// </summary>
public sealed class CostRevaluation : TenantOwnedEntity<Guid>
{
    private CostRevaluation(Guid id)
        : base(id)
    {
    }

    public long MovementId { get; private set; }

    public Guid CostId { get; private set; }

    public Guid RecalculationId { get; private set; }

    public DateOnly PostingDate { get; private set; }

    /// <summary>Con signo, como el movimiento.</summary>
    public decimal PreviousValue { get; private set; }

    public decimal Value { get; private set; }

    public decimal UnitCost { get; private set; }
}

/// <summary>Algo del inventario que alguien debe revisar.</summary>
public sealed class InventoryAlert : TenantOwnedEntity<Guid>
{
    /// <summary>Un recálculo cambió el costo de salidas ya registradas.</summary>
    public const string CostRecalculated = "cost_recalculated";

    /// <summary>Saldo negativo de un producto en un almacén (como mucho una al día).</summary>
    public const string NegativeStock = "negative_stock";

    private InventoryAlert(Guid id)
        : base(id)
    {
    }

    public string Kind { get; private set; } = string.Empty;

    public Guid CompanyId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid? WarehouseId { get; private set; }

    /// <summary>Fecha desde la que aplica (recálculo) o del aviso (negativo).</summary>
    public DateOnly AlertDate { get; private set; }

    public int AffectedMovements { get; private set; }

    /// <summary>Recálculo: cuánto cambió el valor de las salidas. Negativo: la cantidad que falta.</summary>
    public decimal Amount { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; private set; }

    public Guid? AcknowledgedBy { get; private set; }

    /// <summary>Alguien la revisó; deja de estar abierta. Repetirlo no cambia quién ni cuándo.</summary>
    public void Acknowledge(Guid userId, DateTimeOffset now)
    {
        if (AcknowledgedAt is null)
        {
            (AcknowledgedAt, AcknowledgedBy) = (now, userId);
        }
    }
}

/// <summary>Existencias y valor de un lugar al cierre de un periodo: el kardex arranca aquí.</summary>
public sealed class StockSnapshot : TenantOwnedEntity<Guid>
{
    private StockSnapshot(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public DateOnly PeriodEnd { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid WarehouseId { get; private set; }

    public Guid? LocationId { get; private set; }

    public Guid? LotId { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal Value { get; private set; }
}

/// <summary>Valoración de una llave de costo al cierre de un periodo: el recálculo arranca aquí.</summary>
public sealed class CostSnapshot : TenantOwnedEntity<Guid>
{
    private CostSnapshot(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public DateOnly PeriodEnd { get; private set; }

    public Guid CostId { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal Value { get; private set; }

    public decimal AverageCost { get; private set; }

    public decimal LastCost { get; private set; }
}
