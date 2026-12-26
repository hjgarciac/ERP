using Erp.SharedKernel.Domain;

namespace Erp.Modules.Reports.Domain;

/// <summary>Qué se resume por día.</summary>
internal enum SummaryKind
{
    /// <summary>El lugar es la sucursal.</summary>
    Sales = 1,

    /// <summary>El lugar es el almacén.</summary>
    Stock = 2,
}

// Las filas se escriben y se leen con SQL; las clases solo definen las tablas. Su clave es la del dato, sin id propio: se borran y
// se rehacen por día.

/// <summary>Ventas de un producto en un día y una sucursal, en la moneda de la empresa.</summary>
internal sealed class SalesProductDaily : ITenantOwned
{
    public Guid TenantId { get; init; }

    public Guid CompanyId { get; init; }

    public DateOnly Day { get; init; }

    public Guid BranchId { get; init; }

    /// <summary>Vacío en las líneas sin producto.</summary>
    public Guid ProductId { get; init; }

    public decimal Quantity { get; init; }

    public decimal Discount { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Total { get; init; }
}

/// <summary>Ventas a un cliente por un vendedor en un día y una sucursal, en la moneda de la empresa.</summary>
internal sealed class SalesPartyDaily : ITenantOwned
{
    public Guid TenantId { get; init; }

    public Guid CompanyId { get; init; }

    public DateOnly Day { get; init; }

    public Guid BranchId { get; init; }

    /// <summary>Vacío si no lo tiene.</summary>
    public Guid SalespersonId { get; init; }

    /// <summary>Vacío si no lo tiene.</summary>
    public Guid CustomerId { get; init; }

    public int Documents { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Total { get; init; }
}

/// <summary>Movimientos de un producto en un día y un almacén, por tipo.</summary>
internal sealed class StockMovementDaily : ITenantOwned
{
    public Guid TenantId { get; init; }

    public Guid CompanyId { get; init; }

    public DateOnly Day { get; init; }

    public Guid WarehouseId { get; init; }

    public Guid ProductId { get; init; }

    public string Kind { get; init; } = string.Empty;

    public long Movements { get; init; }

    public decimal QuantityIn { get; init; }

    public decimal QuantityOut { get; init; }

    public decimal ValueIn { get; init; }

    public decimal ValueOut { get; init; }
}

/// <summary>
/// Existencias y valor de un producto en un almacén al cierre de un día. Solo hay fila los días con movimiento: vale desde
/// <see cref="Day"/> hasta el día anterior a <see cref="ValidTo"/>.
/// </summary>
internal sealed class StockDaily : ITenantOwned
{
    public Guid TenantId { get; init; }

    public Guid CompanyId { get; init; }

    public Guid WarehouseId { get; init; }

    public Guid ProductId { get; init; }

    public DateOnly Day { get; init; }

    /// <summary>Siguiente día con movimiento; infinito en la última fila.</summary>
    public DateOnly ValidTo { get; init; }

    /// <summary>Lo que cambió ese día.</summary>
    public decimal NetQuantity { get; init; }

    public decimal NetValue { get; init; }

    public decimal Quantity { get; init; }

    public decimal Value { get; init; }

    /// <summary>
    /// Suma de los cierres de todos los días anteriores a <see cref="Day"/>: la diferencia entre dos fechas da el promedio exacto del
    /// periodo sin recorrerlo.
    /// </summary>
    public decimal QuantityDays { get; init; }

    public decimal ValueDays { get; init; }

    /// <summary>Vendido menos devuelto desde el principio hasta el cierre del día.</summary>
    public decimal SoldQuantity { get; init; }

    public decimal SoldCost { get; init; }
}

/// <summary>Día que cambió y falta volver a sumar.</summary>
internal sealed class PendingDay : ITenantOwned
{
    public Guid TenantId { get; init; }

    public SummaryKind Kind { get; init; }

    public Guid CompanyId { get; init; }

    /// <summary>Sucursal o almacén.</summary>
    public Guid PlaceId { get; init; }

    public DateOnly Day { get; init; }

    /// <summary>Sube con cada aviso: si cambia mientras se suma, el día sigue pendiente.</summary>
    public long Version { get; init; }

    /// <summary>Desde cuándo está sin sumar.</summary>
    public DateTimeOffset RequestedAt { get; init; }
}

/// <summary>Estado de los resúmenes del tenant.</summary>
internal sealed class SummaryState : ITenantOwned
{
    public Guid TenantId { get; init; }

    /// <summary>Cuándo se empezó a sumar lo que ya había.</summary>
    public DateTimeOffset StartedAt { get; init; }

    /// <summary>Cuándo se terminó; <c>null</c> = los reportes aún están incompletos.</summary>
    public DateTimeOffset? CompletedAt { get; init; }

    /// <summary>Última pasada del worker sin nada pendiente.</summary>
    public DateTimeOffset RefreshedAt { get; init; }
}
