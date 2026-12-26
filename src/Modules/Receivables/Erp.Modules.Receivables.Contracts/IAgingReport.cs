using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;

namespace Erp.Modules.Receivables.Contracts;

/// <summary>
/// Saldos pendientes de una empresa por antigüedad, en su moneda (ADR-0032). No comprueba permisos: quien llama pasa las sucursales
/// que el usuario alcanza.
/// </summary>
/// <remarks>
/// Lo abonado cubre primero los vencimientos más antiguos. Un saldo en otra moneda vale lo que vale en libros (la tasa con la que se
/// registró o la de la última revaluación).
/// </remarks>
public interface IAgingReport
{
    /// <summary>Una fila por tercero, primero los de mayor saldo. Los totales de todo el reporte vienen solo en la primera página.</summary>
    Task<AgingReportPage> ListAsync(AgingReportFilter filter, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Todas las filas de una vez, para exportarlas.</summary>
    IAsyncEnumerable<AgingPartyRow> StreamAsync(AgingReportFilter filter, CancellationToken cancellationToken);

    Task<AgingTotals> TotalAsync(AgingReportFilter filter, CancellationToken cancellationToken);
}

/// <summary>Qué saldos se cuentan y a qué fecha.</summary>
/// <param name="Branches">Solo las partidas de estas sucursales; <c>null</c> = todas las de la empresa.</param>
/// <param name="AsOf">Fecha con la que se cuentan los días vencidos. Los saldos son siempre los de ahora.</param>
public sealed record AgingReportFilter(LedgerSide Side, Guid CompanyId, IReadOnlyCollection<Guid>? Branches, Guid? PartyId, DateOnly AsOf);

/// <summary>Una página del reporte y los totales de todo él.</summary>
/// <param name="Totals"><c>null</c> desde la segunda página.</param>
public sealed record AgingReportPage(ReportPage<AgingPartyRow> Page, AgingTotals? Totals);

/// <summary>Saldo de un tercero según los días vencidos.</summary>
/// <param name="Current">Aún no vence.</param>
/// <param name="Credits">Saldos a favor sin aplicar (anticipos, notas); no están restados de los rangos.</param>
/// <param name="Balance">Lo pendiente menos los saldos a favor.</param>
public sealed record AgingPartyRow(
    Guid PartyId, decimal Current, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90, decimal Credits, decimal Balance);

public sealed record AgingTotals(
    int Parties, decimal Current, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90, decimal Credits, decimal Balance)
{
    public decimal Overdue => Days1To30 + Days31To60 + Days61To90 + Over90;

    public decimal Pending => Current + Overdue;
}
