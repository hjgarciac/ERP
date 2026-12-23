using System.Security.Cryptography;
using System.Text.Json;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.CO.Documents;
using Erp.SharedKernel.Results;

namespace Erp.Localization.CO.Fiscal;

/// <summary>
/// Ocupa el lugar del adaptador de la DIAN mientras no existe (P26: XML, firma, CUFE, QR y contingencia). Arma un resumen sin
/// validez y solo responde en <see cref="FiscalEnvironment.Simulated"/>: en los demás ambientes falla, nunca finge una validación.
/// </summary>
internal sealed class ProvisionalFiscalAdapter : IFiscalDocumentAdapter
{
    internal static readonly Error NotAvailable =
        new("localization.co.transmission_not_available", "La transmisión a la DIAN aún no está disponible.");

    private static readonly Error Invalid =
        new("localization.co.document_invalid", "El documento no tiene tipo legal o tercero: no se puede transmitir.");

    public bool Handles(string documentType) => ColombianDocumentStates.Electronic.Contains(documentType, StringComparer.Ordinal);

    public Result<FiscalPayload> Build(FiscalDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!Handles(document.DocumentType) || document.LegalType is null || document.Party is null)
        {
            return Result.Failure<FiscalPayload>(Invalid);
        }

        var content = JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = document.LegalType,
            number = document.Number,
            date = document.Date,
            issuer = document.Company.Fiscal.TaxId,
            receiver = document.Party.IdNumber,
            currency = document.Currency,
            total = document.Total,
        });
        return Result.Success(new FiscalPayload(
            document.Id, document.DocumentType, "application/json", content, Convert.ToHexStringLower(SHA256.HashData(content))));
    }

    public Task<Result<FiscalResponse>> SubmitAsync(
        FiscalPayload payload, FiscalEnvironment environment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return Simulated(environment, new FiscalResponse(FiscalOutcome.Accepted, ColombianDocumentStates.Validate, payload.UniqueCode, []));
    }

    public Task<Result<FiscalResponse>> QueryStatusAsync(
        string trackingId, FiscalEnvironment environment, CancellationToken cancellationToken) =>
        Simulated(environment, new FiscalResponse(FiscalOutcome.Accepted, ColombianDocumentStates.Validate, trackingId, []));

    public Task<Result<FiscalResponse>> HandleContingencyAsync(
        FiscalPayload payload, FiscalEnvironment environment, CancellationToken cancellationToken) =>
        Simulated(environment, new FiscalResponse(FiscalOutcome.Unavailable, null, null, []));

    /// <summary>Lo validado no se anula: se corrige con una nota crédito.</summary>
    public Task<Result<FiscalResponse>> CancelAsync(
        FiscalDocument document, string reason, FiscalEnvironment environment, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure<FiscalResponse>(NotAvailable));

    private static Task<Result<FiscalResponse>> Simulated(FiscalEnvironment environment, FiscalResponse response) =>
        Task.FromResult(environment == FiscalEnvironment.Simulated ? Result.Success(response) : Result.Failure<FiscalResponse>(NotAvailable));
}
