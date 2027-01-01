using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.VE.Documents;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Options;

namespace Erp.Localization.VE.Fiscal;

/// <summary>
/// Factura y notas digitales, por medio de la imprenta digital que tenga la empresa. Hoy solo hay simuladas: la que contesta sin red y la que corre
/// aparte, si la instalación la configuró. Una real se agrega a la lista con su propia clase (docs/localization/VE-pendientes.md).
/// </summary>
internal sealed class VenezuelanFiscalAdapter(TimeProvider clock, IHttpClientFactory clients, IOptions<PrinterSimulatorOptions> simulator)
    : IFiscalDocumentAdapter
{
    internal const string FiscalAddress = "ve.fiscal_address";

    private const string VatRegime = "ve.vat_regime";
    private const string Formal = "formal";

    internal static readonly Error ProviderUnknown =
        new("localization.ve.provider_unknown", "La imprenta digital de la conexión no existe o no funciona en ese ambiente.");

    internal static readonly Error Invalid =
        new("localization.ve.document_invalid", "El documento no tiene tipo legal o cliente: no se puede transmitir.");

    internal static readonly Error IssuerIncomplete =
        new("localization.ve.issuer_incomplete", "A la empresa le falta el RIF o el domicilio fiscal: no se puede transmitir.");

    internal static readonly Error CancelNotSupported =
        new("localization.ve.cancel_not_supported", "Un documento con número de control no se anula: se corrige con una nota.");

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    private readonly IDigitalPrinter[] _printers = string.IsNullOrEmpty(simulator.Value.Url)
        ? [new SimulatedDigitalPrinter(clock)]
        : [new SimulatedDigitalPrinter(clock), new PrinterSimulatorClient(clients, simulator)];

    public IReadOnlyList<FiscalProvider> Providers => [.. _printers.Select(p => p.Definition)];

    public bool UsesDetails => true;

    public bool Handles(string documentType) => VenezuelanDocumentStates.Digital.Contains(documentType, StringComparer.Ordinal);

    public FiscalDeliveryRule? DeliveryOf(string documentType) =>
        Handles(documentType) ? new FiscalDeliveryRule(VenezuelanDocumentStates.Deliver) : null;

    /// <summary>
    /// Representación neutra del documento, con lo que la norma manda imprimir. Cada imprenta tiene su formato: su clase lo arma con estos datos.
    /// </summary>
    // TODO-LEGAL: campos obligatorios según el manual técnico del organismo, que aún no se publica. Falta el IGTF, que hoy se calcula al cobrar.
    public Result<FiscalPayload> Build(FiscalDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!Handles(document.DocumentType) || document.LegalType is null || document.Party is not { } party)
        {
            return Result.Failure<FiscalPayload>(Invalid);
        }

        var issuer = document.Company;
        if (issuer.Rif() is not { } rif || issuer.Fiscal.AttributeOn(FiscalAddress, document.Date) is not { Length: > 0 } address)
        {
            return Result.Failure<FiscalPayload>(IssuerIncomplete);
        }

        var formal = issuer.Fiscal.AttributeOn(VatRegime, document.Date) == Formal;
        var content = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                type = document.LegalType,
                number = document.Number,
                date = document.Date,
                issuedAt = document.IssuedAt,
                issuer = new { rif, name = issuer.LegalName, address, formalTaxpayer = formal },
                customer = new { idType = party.IdType, id = party.Rif() ?? party.IdNumber, name = party.Name, address = party.Address, email = party.Email },
                corrects = document.References.Select(r => new { r.Number, r.Date, r.ControlNumber, r.Total, r.Currency }),
                lines = document.Lines.Select(l => new
                {
                    l.Number,
                    l.Code,
                    l.Description,
                    l.Quantity,
                    l.Unit,
                    l.UnitPrice,
                    l.Discount,
                    l.Net,
                    exempt = !formal && l.Taxes.All(t => t.Withholding),
                }),
                exchangeRate = document.ExchangeRate,
                amounts = AmountsOf(document, formal),
            },
            Json);
        return Result.Success(new FiscalPayload(
            document.Id, document.DocumentType, "application/json", content, Convert.ToHexStringLower(SHA256.HashData(content)), document.Number,
            document.IssuedAt));
    }

    public async Task<Result<FiscalResponse>> SubmitAsync(FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return Find(connection) is { } printer
            ? Translate(await printer.SubmitAsync(payload, connection, cancellationToken))
            : Result.Failure<FiscalResponse>(ProviderUnknown);
    }

    public async Task<Result<FiscalResponse>> QueryStatusAsync(
        FiscalTracking tracking, FiscalConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tracking);
        return Find(connection) is { } printer
            ? Translate(await printer.QueryAsync(tracking, connection, cancellationToken))
            : Result.Failure<FiscalResponse>(ProviderUnknown);
    }

    /// <summary>Marca el documento; se sigue enviando igual, con su mismo número.</summary>
    // TODO-LEGAL: en contingencia la norma admite el talonario en papel, que después se registra. El ERP aún no registra esos documentos.
    public Task<Result<FiscalResponse>> HandleContingencyAsync(
        FiscalPayload payload, FiscalConnection connection, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(new FiscalResponse(FiscalOutcome.Unavailable, VenezuelanDocumentStates.EnterContingency, null, [])));

    public Task<Result<FiscalResponse>> CancelAsync(
        FiscalDocument document, string reason, FiscalConnection connection, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure<FiscalResponse>(CancelNotSupported));

    public async Task<Result> TestAsync(FiscalConnection connection, CancellationToken cancellationToken) =>
        Find(connection) is { } printer ? await printer.TestAsync(connection, cancellationToken) : Result.Failure(ProviderUnknown);

    /// <summary>En la moneda del documento y, si es otra, también en la de la empresa. Mismo redondeo que el PDF.</summary>
    private static List<object> AmountsOf(FiscalDocument document, bool formal)
    {
        // Lo que vende un contribuyente formal no es exento: es él quien no cobra el impuesto.
        var exempt = formal ? 0m : document.NetTotal - document.Taxes.Where(t => t is { Withholding: false, Code: VatFigures.Vat }).Sum(t => t.Base);
        var amounts = new List<object> { In(document.Currency, 1m) };
        if (document.Currency != document.Company.BaseCurrency)
        {
            amounts.Add(In(document.Company.BaseCurrency, document.ExchangeRate));
        }

        return amounts;

        object In(string currency, decimal rate) => new
        {
            currency,
            net = VatFigures.Round(document.NetTotal * rate),
            exempt = VatFigures.Round(exempt * rate),
            taxes = document.Taxes.Where(t => !t.Withholding)
                .Select(t => new { t.Code, t.Rate, @base = VatFigures.Round(t.Base * rate), amount = VatFigures.Round(t.Amount * rate) }),
            rounding = VatFigures.Round(document.RoundingAdjustment * rate),
            total = VatFigures.Round(document.Total * rate),
        };
    }

    private IDigitalPrinter? Find(FiscalConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _printers.FirstOrDefault(p => p.Definition.Code == connection.Provider && p.Definition.Environments.Contains(connection.Environment));
    }

    private static Result<FiscalResponse> Translate(Result<PrinterAnswer> answer) => answer.IsFailure
        ? Result.Failure<FiscalResponse>(answer.Error)
        : Result.Success(new FiscalResponse(
            answer.Value.Outcome,
            answer.Value.Outcome switch
            {
                FiscalOutcome.Accepted => VenezuelanDocumentStates.Assign,
                FiscalOutcome.Rejected => VenezuelanDocumentStates.Reject,
                _ => null,
            },
            answer.Value.TrackingId,
            answer.Value.Messages)
        {
            Receipt = answer.Value.Receipt,
        });
}
