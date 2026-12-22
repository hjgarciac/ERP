using Erp.BuildingBlocks.Accounting;
using Erp.Localization.Abstractions.Companies;
using Erp.SharedKernel.Results;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>Datos de un reporte legal, ya leídos por el núcleo.</summary>
/// <param name="Documents">Documentos emitidos en el periodo, anulados incluidos.</param>
/// <param name="Movements">Movimientos contables del periodo.</param>
public sealed record LegalReportInput(
    CompanyProfile Company,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<FiscalDocument> Documents,
    IReadOnlyList<AccountingMovement> Movements);

public sealed record LegalReportFile(string FileName, string ContentType, ReadOnlyMemory<byte> Content);

/// <summary>Libro o reporte que exige la ley del país. Puro: con los mismos datos da el mismo archivo.</summary>
public interface ILegalReport
{
    /// <summary>Estable; su nombre es la traducción <c>localization.reports.{code}</c>.</summary>
    string Code { get; }

    Result<LegalReportFile> Generate(LegalReportInput input);
}
