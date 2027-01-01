using Erp.BuildingBlocks.Accounting;
using Erp.Localization.Abstractions.Companies;
using Erp.SharedKernel.Results;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>Datos de un reporte legal, ya leídos por el núcleo.</summary>
/// <param name="Documents">Documentos emitidos en el periodo, anulados incluidos.</param>
/// <param name="Movements">Movimientos contables del periodo; vacío si el reporte no los usa.</param>
/// <param name="Format">Uno de los que da <see cref="ILegalReport.GetFormats"/>; <c>null</c> si solo hay uno o ninguno.</param>
public sealed record LegalReportInput(
    CompanyProfile Company,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<FiscalDocument> Documents,
    IReadOnlyList<AccountingMovement> Movements,
    string? Format = null)
{
    /// <summary>Comprobantes vigentes del periodo; vacío si el reporte no los pide (<see cref="ILegalReport.UsesCertificates"/>).</summary>
    public IReadOnlyList<FiscalCertificate> Certificates { get; init; } = [];
}

public sealed record LegalReportFile(string FileName, string ContentType, ReadOnlyMemory<byte> Content);

public enum LegalReportPeriod
{
    /// <summary>Entre dos fechas.</summary>
    Range = 1,

    /// <summary>Un año completo.</summary>
    Year = 2,
}

/// <summary>Formato de un reporte.</summary>
/// <param name="Code">Su nombre es la traducción <c>localization.reports.{reporte}.formats.{code}</c>.</param>
/// <param name="Year">Año para el que se definió; <c>null</c> = cualquiera.</param>
/// <param name="Version">Versión oficial del formato.</param>
/// <param name="DocumentTypes">Tipos del núcleo que necesita leer.</param>
public sealed record LegalReportFormat(string Code, int? Year, int Version, IReadOnlyList<string> DocumentTypes);

/// <summary>Libro o reporte que exige la ley del país. Puro: con los mismos datos da el mismo archivo.</summary>
public interface ILegalReport
{
    /// <summary>Estable; su nombre es la traducción <c>localization.reports.{code}</c>.</summary>
    string Code { get; }

    LegalReportPeriod Period => LegalReportPeriod.Range;

    /// <summary>Si no usa los movimientos contables, el núcleo se ahorra leerlos.</summary>
    bool UsesMovements => true;

    /// <summary>Si necesita los números del tercero y el documento que corrige cada uno.</summary>
    bool UsesDetails => false;

    /// <summary>Si necesita los comprobantes de retención del periodo.</summary>
    bool UsesCertificates => false;

    /// <summary>Formatos disponibles para un año; ninguno si el reporte tiene uno solo, sin código.</summary>
    IReadOnlyList<LegalReportFormat> GetFormats(CompanyProfile company, int year) => [];

    Result<LegalReportFile> Generate(LegalReportInput input);
}

/// <summary>Errores comunes de los reportes; sus códigos son contrato público.</summary>
public static class LegalReportErrors
{
    public static readonly Error FormatNotFound = Error.Validation(
        "localization.report.format_not_found", "El reporte no tiene ese formato para ese año.");

    public static readonly Error FormatRequired = Error.Validation(
        "localization.report.format_required", "El reporte tiene varios formatos: indique cuál.");

    /// <summary>Un dato no tiene código oficial en el formato: se corrige en el paquete o en el tercero.</summary>
    public static readonly Error ValueUnmapped = Error.Conflict(
        "localization.report.value_unmapped", "Un dato de un documento no tiene código oficial en el formato.");

    /// <summary>El archivo se presenta por un periodo fijo y las fechas no están dentro de uno solo.</summary>
    public static readonly Error PeriodMismatch = Error.Validation(
        "localization.report.period_mismatch", "El archivo se presenta por un periodo fijo: elija fechas de un solo mes o quincena.");

    /// <summary>Al archivo le falta quien lo presenta.</summary>
    public static readonly Error CompanyIdRequired = Error.Conflict(
        "localization.report.company_id_required", "La empresa no tiene completa la identificación que pide el archivo.");

    /// <summary>El organismo no recibe un archivo vacío: se declara sin él.</summary>
    public static readonly Error Empty = Error.Conflict(
        "localization.report.empty", "No hay nada que informar en ese periodo.");
}
