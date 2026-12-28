using System.Diagnostics.Metrics;
using Erp.BuildingBlocks.Diagnostics;

namespace Erp.Documents.Issuing;

/// <summary>Cuántos documentos se emiten y cuánto tarda emitir uno.</summary>
public static class DocumentMetrics
{
    public const string IssuedMetric = "erp.documents.issued";
    public const string DurationMetric = "erp.documents.issue.duration";

    /// <summary>Nombre de la traza de una emisión.</summary>
    public const string ActivityName = "document.issue";

    public const string Issued = "issued";

    /// <summary>La regla de negocio que no se cumplió la ve el usuario; no es un fallo del sistema.</summary>
    public const string Refused = "refused";
    public const string Failed = "failed";

    private static readonly Counter<long> Documents = ErpTelemetry.Meter.CreateCounter<long>(
        IssuedMetric, "{document}", "Documentos emitidos por tenant y tipo.");

    // El objetivo es 0,5 s: con ese límite exacto el percentil de la alerta no se interpola a través de él.
    private static readonly Histogram<double> Duration = ErpTelemetry.Meter.CreateHistogram(
        DurationMetric,
        "s",
        "Emitir un documento: validar, calcular, numerar, aplicar efectos y confirmar. No incluye guardar el borrador.",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.025, 0.05, 0.075, 0.1, 0.15, 0.2, 0.3, 0.4, 0.5, 0.75, 1, 2, 5, 10] });

    internal static void Record(Guid tenantId, string documentType, string outcome, TimeSpan elapsed)
    {
        Duration.Record(elapsed.TotalSeconds, new("document_type", documentType), new("outcome", outcome));
        if (outcome == Issued)
        {
            Documents.Add(1, new(ErpTelemetry.TenantId, tenantId.ToString()), new("document_type", documentType));
        }
    }
}
