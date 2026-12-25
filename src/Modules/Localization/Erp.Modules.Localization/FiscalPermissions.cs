namespace Erp.Modules.Localization;

/// <summary>Permisos de la transmisión de documentos electrónicos (ADR-0030), el calendario fiscal y los reportes legales (ADR-0031).</summary>
public static class FiscalPermissions
{
    /// <summary>Funcionalidad del plan que los habilita.</summary>
    public const string PlanFeature = "e_invoicing";

    public const string ConnectionRead = "localization.fiscal_connection.read";

    /// <summary>Con qué proveedor transmite una empresa y con qué credenciales.</summary>
    public const string ConnectionManage = "localization.fiscal_connection.manage";

    public const string DocumentRead = "localization.fiscal_document.read";
    public const string DocumentResend = "localization.fiscal_document.resend";

    /// <summary>Enviarle otra vez al tercero un documento ya aceptado.</summary>
    public const string DocumentDeliver = "localization.fiscal_document.deliver";

    public const string CalendarRead = "localization.fiscal_calendar.read";

    /// <summary>Descargar los reportes legales de una empresa: llevan datos de todos sus terceros.</summary>
    public const string ReportExport = "localization.legal_report.export";
}
