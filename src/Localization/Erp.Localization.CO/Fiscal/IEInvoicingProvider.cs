using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Results;

namespace Erp.Localization.CO.Fiscal;

/// <summary>
/// Proveedor tecnológico que transmite a la DIAN (ADR-0009, ADR-0030). Una implementación por proveedor integrado; el resto del
/// paquete no sabe cuál es. Mismas reglas que <see cref="IFiscalDocumentAdapter"/>: repetir una operación no la duplica.
/// </summary>
internal interface IEInvoicingProvider
{
    FiscalProvider Definition { get; }

    Task<Result<ProviderAnswer>> SubmitAsync(FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken);

    Task<Result<ProviderAnswer>> QueryAsync(FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken);

    Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken);
}

/// <summary>Lo que contestó el proveedor, sin saber de los estados del ERP.</summary>
internal sealed record ProviderAnswer(FiscalOutcome Outcome, string? TrackingId = null, params string[] Messages)
{
    /// <summary>Con un documento aceptado, lo que hay que guardar y entregar.</summary>
    public FiscalReceipt? Receipt { get; init; }
}
