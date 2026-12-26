namespace Erp.Modules.Localization.Contracts;

/// <summary>Cuántos documentos hay en cada estado fiscal (ADR-0032). No comprueba permisos.</summary>
public interface IFiscalStatusReport
{
    Task<FiscalStatusResult> CountAsync(FiscalStatusFilter filter, CancellationToken cancellationToken);
}

/// <summary>Qué documentos se cuentan.</summary>
/// <param name="Branches">Solo los de estas sucursales; <c>null</c> = todos los de la empresa.</param>
/// <param name="From">Con <paramref name="To"/>, los días en que se emitieron, en <paramref name="TimeZone"/> (IANA).</param>
public sealed record FiscalStatusFilter(
    Guid CompanyId, IReadOnlyCollection<Guid>? Branches, DateOnly From, DateOnly To, string TimeZone);

/// <summary>Los conteos y hasta cuándo llegan los datos.</summary>
/// <param name="DataAsOf">Hasta cuándo llegan los datos si van retrasados; <c>null</c> si están al día.</param>
public sealed record FiscalStatusResult(IReadOnlyList<FiscalStatusCount> Counts, DateTimeOffset? DataAsOf);

/// <summary>Cuántos documentos de un tipo están en un estado.</summary>
/// <param name="Status">El de la última transmisión de cada documento: <c>queued</c>, <c>accepted</c>, <c>rejected</c>...</param>
/// <param name="InContingency">De ellos, los que se emitieron en contingencia y siguen sin resolverse.</param>
public sealed record FiscalStatusCount(string DocumentType, string Status, long Documents, long InContingency);
