using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Results;

namespace Erp.Localization.VE.Fiscal;

/// <summary>
/// Imprenta digital autorizada que asigna los números de control (ADR-0042). Una implementación por imprenta integrada; el resto del paquete no sabe
/// cuál es. Mismas reglas que <see cref="IFiscalDocumentAdapter"/>: repetir una operación no la duplica.
/// </summary>
internal interface IDigitalPrinter
{
    FiscalProvider Definition { get; }

    Task<Result<PrinterAnswer>> SubmitAsync(FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken);

    Task<Result<PrinterAnswer>> QueryAsync(FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken);

    Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken);
}

/// <summary>Lo que contestó la imprenta, sin saber de los estados del ERP.</summary>
internal sealed record PrinterAnswer(FiscalOutcome Outcome, string? TrackingId = null, params string[] Messages)
{
    /// <summary>Con un documento aceptado, su número de control y los datos de la imprenta.</summary>
    public FiscalReceipt? Receipt { get; init; }
}

/// <summary>
/// Datos de la imprenta que van impresos en cada documento (<see cref="FiscalReceipt.Details"/>). Las plantillas los leen por estos nombres.
/// </summary>
// TODO-LEGAL: confirmar la lista con el manual técnico del organismo.
internal static class PrinterDetails
{
    public const string Name = "printer_name";
    public const string TaxId = "printer_tax_id";

    /// <summary>Nomenclatura de la providencia que la autorizó.</summary>
    public const string Authorization = "authorization";
    public const string AuthorizationDate = "authorization_date";
    public const string RangeFrom = "range_from";
    public const string RangeTo = "range_to";

    /// <summary>Cuándo asignó el número de control.</summary>
    public const string AssignedOn = "assigned_on";

    public static readonly string[] All = [Name, TaxId, Authorization, AuthorizationDate, RangeFrom, RangeTo, AssignedOn];
}
