using System.Data.Common;
using Erp.BuildingBlocks.Menu;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.Documents.States;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Erp.SharedKernel.Results;
using DocumentTypeDefinition = Erp.Documents.States.DocumentTypeDefinition;

namespace Erp.Modules.Purchasing.Application;

/// <summary>Documento del proveedor que se va a certificar, con sus números.</summary>
internal sealed record CertificateSource(Document Document, SupplierReference? Reference);

/// <summary>Los comprobantes en la misma unidad de trabajo que el motor de documentos.</summary>
internal interface ICertificateStore
{
    void Add(WithholdingCertificate certificate, IReadOnlyList<WithholdingCertificateLine> lines);

    /// <summary>Esos documentos, con sus impuestos y sin líneas, solo para leerlos.</summary>
    Task<IReadOnlyList<CertificateSource>> SourcesAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken);

    /// <summary>Líneas de un comprobante, también las que aún no se guardaron.</summary>
    Task<IReadOnlyList<WithholdingCertificateLine>> LinesAsync(Guid certificateId, CancellationToken cancellationToken);

    /// <summary>
    /// Bloquea esos documentos hasta el final de la transacción en curso y dice cuáles siguen emitidos y sin anular. Con ellos bloqueados, nadie
    /// más los certifica ni los anula a la vez.
    /// </summary>
    Task<IReadOnlyCollection<Guid>> LockAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken);

    /// <summary>Un comprobante emitido y no anulado que ya tenga alguno de esos documentos.</summary>
    /// <param name="taxCode"><c>null</c> = de cualquier retención.</param>
    Task<CertificateTaken?> FindActiveAsync(IReadOnlyCollection<Guid> documentIds, string? taxCode, CancellationToken cancellationToken);
}

/// <summary>Documento que ya está en un comprobante.</summary>
internal sealed record CertificateTaken(Guid SourceDocumentId, string? Number);

/// <summary>
/// Emite y anula comprobantes de retención. El comprobante es un documento del motor: de ahí salen su consecutivo, su PDF, su anulación con
/// motivo y que sea inmutable. Lo retenido ya se descontó al registrar cada factura, así que no mueve cartera (ADR-0040).
/// </summary>
internal sealed class CertificateIssuer(
    IPurchasingEngine engine, ICertificateStore store, IPurchasingStore parts, IOrganizationDirectory organization,
    IWithholdingCertificates certificates, IDocumentCurrencies currencies)
{
    public const int MaxDocuments = 200;

    /// <summary>Clave de traducción de su única línea; el detalle va en las líneas del comprobante.</summary>
    private const string LineText = "purchasing.withholding_certificate.line";

    public async Task<Result<Document>> IssueAsync(
        Guid branchId, Guid supplierId, string taxCode, IReadOnlyCollection<Guid> documentIds, string? notes, CancellationToken cancellationToken)
    {
        if (await organization.FindBranchAsync(branchId, cancellationToken) is not { IsActive: true } branch)
        {
            return Result.Failure<Document>(PurchasingErrors.BranchNotFound);
        }

        if (!await certificates.UsesAsync(branch.CompanyId, taxCode, cancellationToken))
        {
            return Result.Failure<Document>(CertificateErrors.TaxInvalid.With("taxCode", taxCode));
        }

        if ((await currencies.FindAsync(branch.CompanyBaseCurrency, cancellationToken))?.Currency is not { } currency)
        {
            return Result.Failure<Document>(DocumentErrors.CurrencyUnknown);
        }

        var sources = (await store.SourcesAsync(documentIds, cancellationToken)).ToDictionary(s => s.Document.Id);
        var header = new DocumentHeader(branch.CompanyId, branch.Id, branch.CompanyBaseCurrency, branch.CompanyBaseCurrency)
        {
            PartyId = supplierId,
            Notes = notes,
        };
        var created = engine.CreateDraft(PurchasingDocumentTypes.WithholdingCertificate, header);
        if (created.IsFailure)
        {
            return created;
        }

        var certificate = created.Value;
        parts.MarkNew(certificate.Id);
        var lines = new List<WithholdingCertificateLine>();
        foreach (var id in documentIds.Distinct())
        {
            var added = sources.TryGetValue(id, out var source) && CanCertify(source.Document, branch.Id, supplierId)
                ? WithholdingCertificateLine.Of(
                    certificate.Id, lines.Count + 1, source.Document, source.Reference, taxCode,
                    amount => decimal.Round(amount * source.Document.ExchangeRate, currency.DecimalPlaces, currency.Rounding))
                : [];
            if (added.Count == 0)
            {
                return Result.Failure<Document>(CertificateErrors.SourceInvalid.With("documentId", id));
            }

            lines.AddRange(added);
        }

        var total = lines.Sum(l => l.Withheld);
        if (total <= 0)
        {
            return Result.Failure<Document>(CertificateErrors.TotalInvalid.With("total", total));
        }

        var line = certificate.AddLine(new DocumentLineData(LineText, 1m, "unit", 1m, total));
        if (line.IsFailure)
        {
            return Result.Failure<Document>(line.Error);
        }

        store.Add(WithholdingCertificate.Create(certificate.Id, taxCode), lines);
        var calculated = await engine.RecalculateAsync(certificate, cancellationToken);
        if (calculated.IsFailure)
        {
            return Result.Failure<Document>(calculated.Error);
        }

        await engine.SaveAsync(cancellationToken);
        var issued = await engine.IssueAsync(certificate.Id, null, cancellationToken);
        if (issued.IsFailure)
        {
            // No hay borradores de comprobante: corregir y reintentar no debe ir acumulándolos.
            parts.Forget();
            if (await engine.FindAsync(certificate.Id, cancellationToken) is { } draft &&
                (await engine.DeleteDraftAsync(draft, cancellationToken)).IsSuccess)
            {
                await engine.SaveAsync(cancellationToken);
            }
        }

        return issued;
    }

    /// <summary>Lo deja sin efecto: sus documentos se pueden certificar otra vez, con otro número.</summary>
    public async Task<Result<Document>> VoidAsync(Guid id, string reason, uint? version, CancellationToken cancellationToken) =>
        await FindAsync(id, cancellationToken) is null
            ? Result.Failure<Document>(CertificateErrors.NotFound)
            : await engine.TransitionAsync(id, DocumentTrack.Lifecycle, DocumentStates.Void, reason, version, cancellationToken);

    /// <summary>El comprobante emitido; <c>null</c> si no existe o es otro documento.</summary>
    public async Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await engine.FindAsync(id, cancellationToken) is { DocumentType: PurchasingDocumentTypes.WithholdingCertificate, IsEditable: false } found
            ? found
            : null;

    private static bool CanCertify(Document source, Guid branchId, Guid supplierId) =>
        source is { IsEditable: false, IsVoided: false } && source.BranchId == branchId && source.PartyId == supplierId &&
        PurchasingDocumentTypes.Withheld.Contains(source.DocumentType, StringComparer.Ordinal);
}

/// <summary>
/// Al emitir un comprobante, con sus documentos bloqueados: siguen vigentes y ninguno está ya en otro. Dos usuarios que certifican la misma
/// factura a la vez esperan uno al otro, y el segundo no emite.
/// </summary>
internal sealed class CertificateSourcesEffect(ICertificateStore store) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) => type.Code == PurchasingDocumentTypes.WithholdingCertificate;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken) =>
        Result.Success<IPreparedEffect>(new Prepared(store, await store.LinesAsync(document.Id, cancellationToken)));

    private sealed class Prepared(ICertificateStore store, IReadOnlyList<WithholdingCertificateLine> lines) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            Guid[] sources = [.. lines.Select(l => l.SourceDocumentId).Distinct()];
            var valid = await store.LockAsync(sources, cancellationToken);
            if (sources.FirstOrDefault(s => !valid.Contains(s)) is var missing && missing != Guid.Empty)
            {
                return Result.Failure(CertificateErrors.SourceInvalid.With("documentId", missing));
            }

            return await store.FindActiveAsync(sources, lines[0].TaxCode, cancellationToken) is { } taken
                ? Result.Failure(CertificateErrors.AlreadyCertified.With("documentId", taken.SourceDocumentId).With("number", taken.Number))
                : Result.Success();
        }
    }
}

/// <summary>Una factura o nota que está en un comprobante vigente no se anula: el proveedor ya tiene el papel.</summary>
internal sealed class CertifiedSourceEffect(ICertificateStore store) : IDocumentTransitionEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type, DocumentTrack track, DocumentTransition transition) =>
        PurchasingDocumentTypes.Withheld.Contains(type.Code, StringComparer.Ordinal) && track == DocumentTrack.Lifecycle &&
        type.Lifecycle.FindState(transition.To)?.IsVoided == true;

    public Task<Result<IPreparedEffect>> PrepareAsync(Document document, DocumentTransition transition, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success<IPreparedEffect>(new Prepared(store)));

    private sealed class Prepared(ICertificateStore store) : IPreparedEffect
    {
        public async Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            await store.LockAsync([document.Id], cancellationToken);
            return await store.FindActiveAsync([document.Id], null, cancellationToken) is { } taken
                ? Result.Failure(CertificateErrors.SourceCertified.With("number", taken.Number))
                : Result.Success();
        }
    }
}

/// <summary>El menú solo los muestra si alguna empresa del tenant los entrega.</summary>
internal sealed class CertificatesMenuCondition(IWithholdingCertificates certificates) : IMenuCondition
{
    public const string Item = "purchasing.withholding_certificates";

    public IReadOnlyCollection<string> Items { get; } = [Item];

    public Task<bool> IsMetAsync(CancellationToken cancellationToken) => certificates.AreUsedAsync(cancellationToken);
}

/// <summary>Agrega al PDF del comprobante, como <c>certificate</c>, qué se retuvo y en qué documentos.</summary>
internal sealed class CertificatePrintData(ICertificateStore store) : IDocumentPrintDataSource
{
    public async Task AddAsync(Document document, IDictionary<string, object?> model, CancellationToken cancellationToken)
    {
        if (document.DocumentType != PurchasingDocumentTypes.WithholdingCertificate)
        {
            return;
        }

        var lines = await store.LinesAsync(document.Id, cancellationToken);
        model["certificate"] = new Dictionary<string, object?>
        {
            ["tax"] = lines[0].TaxCode,
            ["total"] = lines.Sum(l => l.Withheld),
            ["lines"] = lines.Select(l => (object?)new Dictionary<string, object?>
            {
                ["number"] = l.LineNumber,
                ["type"] = l.SourceType,
                ["document"] = l.SourceNumber,
                ["control_number"] = l.ControlNumber,
                ["date"] = l.SourceDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ["total"] = l.SourceTotal,
                ["net"] = l.SourceNet,
                ["base"] = l.TaxBase,
                ["rate"] = l.Rate,
                ["withheld"] = l.Withheld,
                ["taxes"] = l.Taxes.Select(t => (object?)new Dictionary<string, object?>
                {
                    ["code"] = t.Code,
                    ["rate"] = t.Rate,
                    ["base"] = t.Base,
                    ["amount"] = t.Amount,
                }).ToList(),
            }).ToList(),
        };
    }
}
