using Erp.BuildingBlocks.Messaging;

namespace Erp.Modules.Sales.Contracts;

/// <summary>
/// Se emitió o se anuló una venta o una nota de ese día. Es un aviso para volver a sumarlo con <see cref="ISalesSummarySource"/>:
/// repetirlo no cambia nada. Va aparte de los eventos del documento para no depender de sus demás consumidores (el PDF).
/// </summary>
public sealed record SalesDayChanged(SalesDay Day) : IIntegrationEvent;

/// <summary>
/// Ventas de un día ya sumadas, para las tablas de resumen (ADR-0032). Lee la base principal, no la réplica: un resumen se
/// recalcula justo después del documento que lo cambió. No comprueba permisos.
/// </summary>
/// <remarks>
/// Cuentan las facturas, tiquetes y notas débito emitidos y sin anular; las notas crédito restan en su propia fecha. Los importes
/// van en la moneda de la empresa, con la tasa de cada documento.
/// </remarks>
public interface ISalesSummarySource
{
    /// <summary>Días con algún documento de venta emitido, anulado o no.</summary>
    Task<IReadOnlyList<SalesDay>> ListDaysAsync(CancellationToken cancellationToken);

    Task<SalesDayTotals> ReadDayAsync(SalesDay day, CancellationToken cancellationToken);
}

public sealed record SalesDay(Guid CompanyId, Guid BranchId, DateOnly Day);

public sealed record SalesDayTotals(IReadOnlyList<ProductSales> Products, IReadOnlyList<PartySales> Parties);

/// <summary>Lo vendido de un producto en el día.</summary>
/// <param name="ProductId">La variante, si la línea es de una; <c>null</c> = líneas sin producto (cargos, redondeos).</param>
/// <param name="Quantity">En la unidad base. Una nota que solo corrige el valor no la cambia.</param>
/// <param name="Net">Después de descuentos y antes de impuestos.</param>
public sealed record ProductSales(Guid? ProductId, decimal Quantity, decimal Discount, decimal Net, decimal Tax, decimal Total);

/// <summary>Lo vendido en el día por un vendedor a un cliente.</summary>
/// <param name="Documents">Facturas y tiquetes; las notas no cuentan.</param>
public sealed record PartySales(Guid? SalespersonId, Guid? PartyId, int Documents, decimal Net, decimal Tax, decimal Total);
