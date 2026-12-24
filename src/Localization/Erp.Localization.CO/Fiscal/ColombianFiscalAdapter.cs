using System.Security.Cryptography;
using System.Text.Json;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.CO.Documents;
using Erp.SharedKernel.Results;

namespace Erp.Localization.CO.Fiscal;

/// <summary>
/// Documentos electrónicos ante la DIAN, por medio del proveedor que tenga la empresa. Hoy solo está el simulador: el proveedor real
/// se agrega a la lista con su propia clase (docs/localization/CO-pendientes.md).
/// </summary>
internal sealed class ColombianFiscalAdapter(TimeProvider clock) : IFiscalDocumentAdapter
{
    internal static readonly Error ProviderUnknown =
        new("localization.co.provider_unknown", "El proveedor de la conexión no existe o no funciona en ese ambiente.");

    internal static readonly Error Invalid =
        new("localization.co.document_invalid", "El documento no tiene tipo legal o tercero: no se puede transmitir.");

    private static readonly Error CancelNotSupported =
        new("localization.co.cancel_not_supported", "Un documento transmitido no se anula: se corrige con una nota.");

    private readonly IEInvoicingProvider[] _providers = [new SimulatedEInvoicingProvider(clock)];

    public IReadOnlyList<FiscalProvider> Providers => [.. _providers.Select(p => p.Definition)];

    public bool Handles(string documentType) => ColombianDocumentStates.Electronic.Contains(documentType, StringComparer.Ordinal);

    public FiscalDeliveryRule? DeliveryOf(string documentType) =>
        ColombianDocumentStates.DeliveredToParty.Contains(documentType, StringComparer.Ordinal)
            ? new FiscalDeliveryRule(ColombianDocumentStates.Deliver)
            : null;

    /// <summary>
    /// Representación neutra del documento. No es el XML legal: con un proveedor tecnológico lo arma y lo firma él a partir de
    /// estos datos.
    /// </summary>
    // TODO-LEGAL: campos obligatorios, CUFE y su algoritmo. El código único de aquí es la huella del contenido, no un CUFE.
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
            issuedAt = document.IssuedAt,
            issuer = new { idType = document.Company.Fiscal.TaxIdType, id = document.Company.Fiscal.TaxId, checkDigit = document.Company.Fiscal.TaxIdCheckDigit },
            receiver = new { idType = document.Party.IdType, id = document.Party.IdNumber, checkDigit = document.Party.CheckDigit, name = document.Party.Name },
            currency = document.Currency,
            exchangeRate = document.ExchangeRate,
            references = document.References.Select(r => new { r.Number, r.Date }),
            lines = document.Lines.Select(l => new { l.Number, l.Description, l.Quantity, l.Unit, l.UnitPrice, l.Discount, l.Net, l.Total }),
            taxes = document.Taxes,
            net = document.NetTotal,
            tax = document.TaxTotal,
            withholding = document.WithholdingTotal,
            rounding = document.RoundingAdjustment,
            total = document.Total,
            payable = document.PayableTotal,
        });
        return Result.Success(new FiscalPayload(
            document.Id, document.DocumentType, "application/json", content, Convert.ToHexStringLower(SHA256.HashData(content)), document.Number,
            document.IssuedAt));
    }

    public async Task<Result<FiscalResponse>> SubmitAsync(FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return Find(connection) is { } provider
            ? Translate(await provider.SubmitAsync(payload, connection, cancellationToken))
            : Result.Failure<FiscalResponse>(ProviderUnknown);
    }

    public async Task<Result<FiscalResponse>> QueryStatusAsync(
        FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tracking);
        return Find(connection) is { } provider
            ? Translate(await provider.QueryAsync(tracking, connection, cancellationToken))
            : Result.Failure<FiscalResponse>(ProviderUnknown);
    }

    /// <summary>Marca el documento; se sigue enviando igual, con su mismo número.</summary>
    // TODO-LEGAL: cuándo se entra en contingencia, con qué numeración, qué recibe el cliente y en qué plazo se transmite después.
    public Task<Result<FiscalResponse>> HandleContingencyAsync(
        FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(new FiscalResponse(FiscalOutcome.Unavailable, ColombianDocumentStates.EnterContingency, null, [])));

    public Task<Result<FiscalResponse>> CancelAsync(
        FiscalDocument document, string reason, FiscalConnection connection, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure<FiscalResponse>(CancelNotSupported));

    public async Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken) =>
        Find(connection) is { } provider ? await provider.TestAsync(connection, cancellationToken) : Result.Failure(ProviderUnknown);

    private IEInvoicingProvider? Find(FiscalConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _providers.FirstOrDefault(p => p.Definition.Code == connection.Provider && p.Definition.Environments.Contains(connection.Environment));
    }

    private static Result<FiscalResponse> Translate(Result<ProviderAnswer> answer) => answer.IsFailure
        ? Result.Failure<FiscalResponse>(answer.Error)
        : Result.Success(new FiscalResponse(
            answer.Value.Outcome,
            answer.Value.Outcome switch
            {
                FiscalOutcome.Accepted => ColombianDocumentStates.Validate,
                FiscalOutcome.Rejected => ColombianDocumentStates.Reject,
                _ => null,
            },
            answer.Value.TrackingId,
            answer.Value.Messages)
        {
            Receipt = answer.Value.Receipt,
        });
}
