using Erp.SharedKernel.Results;

namespace Erp.Modules.Reports.Domain;

internal static class ReportErrors
{
    /// <summary>No existe, o el permiso no alcanza a ninguna de sus sucursales o almacenes.</summary>
    public static readonly Error CompanyNotFound = Error.NotFound("reports.company_not_found", "La empresa no existe o no puede ver sus datos.");

    public static readonly Error PeriodInvalid = Error.Validation(
        "reports.period_invalid", "La fecha final no puede ser anterior a la inicial ni el periodo mayor que el máximo permitido.");

    /// <summary>Con <c>name</c> y <c>allowed</c>.</summary>
    public static readonly Error OptionInvalid = Error.Validation("reports.option_invalid", "El reporte no tiene esa opción.");

    public static readonly Error PartyFilterUnsupported = Error.Validation(
        "reports.party_filter_unsupported", "Las ventas por producto no se pueden filtrar por cliente ni por vendedor.");
}
