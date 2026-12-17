using Erp.Modules.Inventory.Contracts;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Inventory.Domain;

/// <summary>Línea del libro de inventario. No se cambia ni se borra: un error se corrige con otro movimiento.</summary>
public sealed class StockMovement : TenantOwnedEntity<long>
{
    private StockMovement(long id)
        : base(id)
    {
    }

    public Guid ProductId { get; private set; }

    public Guid WarehouseId { get; private set; }

    public Guid? LocationId { get; private set; }

    public Guid? LotId { get; private set; }

    /// <summary>Con serie, hay un movimiento por cada una.</summary>
    public Guid? SerialId { get; private set; }

    public MovementKind Kind { get; private set; }

    /// <summary>En la unidad del documento; negativa si sale.</summary>
    public decimal Quantity { get; private set; }

    public string Unit { get; private set; } = string.Empty;

    /// <summary>En la unidad base del producto, con el mismo signo.</summary>
    public decimal QtyBase { get; private set; }

    /// <summary>
    /// Por unidad base, en la moneda de la empresa, el día en que se registró. <c>null</c> solo en movimientos anteriores al
    /// costeo. Un recálculo no lo cambia: deja una revaloración.
    /// </summary>
    public decimal? UnitCost { get; private set; }

    /// <summary>Valor con signo (negativo si sale), 4 decimales. <c>null</c> solo antes del costeo.</summary>
    public decimal? Value { get; private set; }

    /// <summary>Empresa del almacén.</summary>
    public Guid? CompanyId { get; private set; }

    /// <summary>Llave de costo (<see cref="ProductCost"/>) que valoró el movimiento.</summary>
    public Guid? CostId { get; private set; }

    /// <summary>Cómo se valora al recalcular.</summary>
    public CostBasis? CostBasis { get; private set; }

    /// <summary>En la entrada de una transferencia, la salida de la que viene.</summary>
    public long? PairId { get; private set; }

    /// <summary>Documento que lo causó, p. ej. <c>sales.invoice</c>.</summary>
    public string SourceType { get; private set; } = string.Empty;

    public Guid SourceId { get; private set; }

    public Guid? SourceLineId { get; private set; }

    /// <summary>Fecha contable, en la zona horaria de la sucursal.</summary>
    public DateOnly PostingDate { get; private set; }

    /// <summary>Versión de las reglas que decidió si podía quedar negativo.</summary>
    public Guid? RuleSetId { get; private set; }
}
