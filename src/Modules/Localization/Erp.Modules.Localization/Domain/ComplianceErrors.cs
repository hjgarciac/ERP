using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Domain;

/// <summary>Códigos estables del calendario fiscal y los reportes legales.</summary>
public static class ComplianceErrors
{
    public static readonly Error ReportNotFound =
        Error.NotFound("localization.report.not_found", "La empresa no tiene ese reporte.");

    public static readonly Error PeriodInvalid = Error.Validation(
        "localization.report.period_invalid", "Indique el año, si el reporte es anual, o dos fechas en orden.");

    public static readonly Error PeriodTooLong = Error.Validation(
        "localization.report.period_too_long", "El periodo no puede pasar de un año.");
}
