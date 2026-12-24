using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.XX.Documents;
using Erp.SharedKernel.Results;

namespace Erp.Localization.XX.Fiscal;

/// <summary>
/// Adaptador de ejemplo: arma un XML inventado y solo sabe trabajar en <see cref="FiscalEnvironment.Simulated"/>. El de verdad
/// llama al proveedor con <c>HttpClient</c>; lo ejecuta un worker, nunca la transacción de negocio.
/// </summary>
// TODO-LEGAL: formato, firma, código único y respuestas del organismo.
internal sealed class TemplateFiscalAdapter : IFiscalDocumentAdapter
{
    private static readonly Error NotAvailable =
        new("localization.xx.environment_not_available", "La plantilla solo funciona en el ambiente simulado.");

    /// <summary>Uno por proveedor que el paquete sepa usar; la empresa elige y llena sus campos.</summary>
    public IReadOnlyList<FiscalProvider> Providers { get; } = [new("simulated", [FiscalEnvironment.Simulated], [])];

    public bool Handles(string documentType) => TemplateDocumentStates.Transmitted.Contains(documentType, StringComparer.Ordinal);

    /// <summary>Todos se le envían al cliente, sin un estado propio para eso.</summary>
    // TODO-LEGAL: qué documentos se entregan y si la entrega cambia su estado.
    public FiscalDeliveryRule? DeliveryOf(string documentType) => Handles(documentType) ? new FiscalDeliveryRule(null) : null;

    public Result<FiscalPayload> Build(FiscalDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!Handles(document.DocumentType) || document.LegalType is null || document.Party is null)
        {
            return Result.Failure<FiscalPayload>(new Error("localization.xx.document_invalid", "El documento no se puede transmitir."));
        }

        var xml = new XDocument(new XElement(
            "document",
            new XAttribute("type", document.LegalType),
            new XAttribute("number", document.Number ?? string.Empty),
            new XAttribute("date", document.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XAttribute("currency", document.Currency),
            new XElement("issuer", document.Company.Fiscal.TaxId),
            new XElement("receiver", new XAttribute("idType", document.Party.IdType), document.Party.IdNumber),
            document.References.Select(r => new XElement("corrects", r.Number)),
            document.Lines.Select(l => new XElement(
                "line", new XAttribute("number", l.Number), new XAttribute("quantity", l.Quantity), new XAttribute("net", l.Net), l.Description)),
            document.Taxes.Select(t => new XElement(
                "tax", new XAttribute("code", t.Code), new XAttribute("rate", t.Rate), new XAttribute("base", t.Base), new XAttribute("amount", t.Amount))),
            new XElement("total", document.Total)));
        var content = Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting));
        return Result.Success(new FiscalPayload(
            document.Id, document.DocumentType, "application/xml", content, Convert.ToHexStringLower(SHA256.HashData(content)), document.Number,
            document.IssuedAt));
    }

    public Task<Result<FiscalResponse>> SubmitAsync(
        FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        // El código único sale del contenido: transmitir dos veces lo mismo da el mismo seguimiento.
        return Simulated(connection, new FiscalResponse(FiscalOutcome.Pending, null, payload.UniqueCode, []));
    }

    public Task<Result<FiscalResponse>> QueryStatusAsync(
        FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken) =>
        Simulated(connection, new FiscalResponse(FiscalOutcome.Accepted, TemplateDocumentStates.Accept, tracking?.TrackingId, []));

    public Task<Result<FiscalResponse>> HandleContingencyAsync(
        FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken) =>
        Simulated(connection, new FiscalResponse(FiscalOutcome.Pending, TemplateDocumentStates.EnterContingency, payload?.UniqueCode, []));

    public Task<Result<FiscalResponse>> CancelAsync(
        FiscalDocument document, string reason, FiscalConnection connection, CancellationToken cancellationToken) =>
        Simulated(connection, new FiscalResponse(FiscalOutcome.Accepted, null, null, [reason]));

    public Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken) =>
        Task.FromResult(connection?.Environment == FiscalEnvironment.Simulated ? Result.Success() : Result.Failure(NotAvailable));

    private static Task<Result<FiscalResponse>> Simulated(FiscalConnection connection, FiscalResponse response) =>
        Task.FromResult(connection?.Environment == FiscalEnvironment.Simulated ? Result.Success(response) : Result.Failure<FiscalResponse>(NotAvailable));
}
