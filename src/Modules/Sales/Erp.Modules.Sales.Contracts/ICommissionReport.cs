using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;

namespace Erp.Modules.Sales.Contracts;

/// <summary>
/// Comisiones de los vendedores de una empresa, en su moneda (ADR-0037). No comprueba permisos: quien llama pasa las sucursales que el
/// usuario alcanza.
/// </summary>
/// <remarks>
/// Cada movimiento cuenta en su fecha: anular en febrero una venta de enero resta en febrero. Por eso puede no coincidir con las ventas
/// del reporte de ventas, que quita la anulada de su día.
/// </remarks>
public interface ICommissionReport
{
    /// <summary>Una fila por vendedor, primero los de mayor comisión. Los totales vienen solo en la primera página.</summary>
    Task<CommissionPage<CommissionSalespersonRow, CommissionTotals>> ListAsync(
        CommissionReportFilter filter, PageRequest page, CancellationToken cancellationToken);

    IAsyncEnumerable<CommissionSalespersonRow> StreamAsync(CommissionReportFilter filter, CancellationToken cancellationToken);

    /// <summary>Los movimientos, primero los más recientes.</summary>
    Task<CommissionPage<CommissionMovement, CommissionMovementTotals>> ListMovementsAsync(
        CommissionReportFilter filter, PageRequest page, CancellationToken cancellationToken);

    IAsyncEnumerable<CommissionMovement> StreamMovementsAsync(CommissionReportFilter filter, CancellationToken cancellationToken);
}

/// <summary>Qué comisiones se piden: de una empresa, entre dos fechas incluidas.</summary>
/// <param name="Branches">Solo los movimientos de estas sucursales; <c>null</c> = todas las de la empresa.</param>
public sealed record CommissionReportFilter(
    Guid CompanyId, IReadOnlyCollection<Guid>? Branches, DateOnly From, DateOnly To, Guid? SalespersonId);

/// <summary>Una página del reporte con los totales de todo lo filtrado.</summary>
/// <param name="Totals"><c>null</c> desde la segunda página.</param>
public sealed record CommissionPage<TRow, TTotals>(ReportPage<TRow> Page, TTotals? Totals)
    where TTotals : class;

/// <summary>Comisión de un vendedor en el periodo.</summary>
/// <param name="Sales">Ventas netas que comisionan, ya restadas las devoluciones y anulaciones.</param>
/// <param name="Earned">Lo que sumaron facturas, tiquetes y notas débito.</param>
/// <param name="Subtracted">Lo que restaron notas crédito y anulaciones, en positivo; anular una nota crédito lo reduce.</param>
/// <param name="Net">Lo ganado menos lo restado; negativo si en el periodo se devolvió más de lo que se vendió.</param>
public sealed record CommissionSalespersonRow(Guid SalespersonId, decimal Sales, decimal Earned, decimal Subtracted, decimal Net);

public sealed record CommissionTotals(int Salespeople, decimal Sales, decimal Earned, decimal Subtracted, decimal Net);

/// <summary>Lo que un documento le sumó o le restó a un vendedor.</summary>
/// <param name="Day"><c>2026-01-31</c>: la del documento o el día en que se anuló.</param>
/// <param name="IsReversal">Es la anulación del documento.</param>
/// <param name="Sales">Valor neto que comisiona; negativo si resta.</param>
/// <param name="Percent">El porcentaje usado.</param>
/// <param name="Amount">Comisión; negativa si resta.</param>
public sealed record CommissionMovement(
    Guid Id, string Day, Guid SalespersonId, Guid DocumentId, string DocumentType, string? Number, Guid? CustomerId, bool IsReversal, decimal Sales,
    decimal Percent, decimal Amount);

public sealed record CommissionMovementTotals(long Movements, decimal Sales, decimal Amount);
