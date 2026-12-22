using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Purchasing.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Application;

/// <summary>Lo propio de compras de un documento.</summary>
/// <param name="Reference">Número del proveedor, documento que corrige y motivo; <c>null</c> si no tiene.</param>
/// <param name="ReceiptLines">Vencimiento y series de las líneas (recepciones y devoluciones).</param>
internal sealed record PurchasingParts(SupplierReference? Reference, IReadOnlyDictionary<Guid, ReceiptLine> ReceiptLines);

/// <summary>Todo lo de un documento de compra, para mostrarlo.</summary>
internal sealed record PurchasingDocumentView(
    Document Document,
    uint Version,
    PurchasingParts Parts,
    IReadOnlyList<PurchaseApproval> Approvals,
    IReadOnlyList<DocumentLink> Links,
    IReadOnlyList<LinePending>? Pending,
    IReadOnlyList<ReceiptCost> Costs,
    IReadOnlyList<InvoiceMatch> Matches,
    string? CorrectedNumber = null,
    Erp.Modules.Parties.Contracts.PartyName? Supplier = null);

/// <summary>
/// Las tablas propias de compras, en la misma unidad de trabajo que el motor de documentos: los efectos leen de aquí lo que
/// la emisión va a guardar.
/// </summary>
internal interface IPurchasingStore
{
    /// <summary>Un documento nuevo, que aún no está en la base: no hay nada que cargar.</summary>
    void MarkNew(Guid documentId);

    /// <summary>El motor vació la unidad de trabajo tras una falla: hay que volver a cargar.</summary>
    void Forget();

    /// <summary>Carga una vez por petición lo de compras del documento y lo devuelve.</summary>
    Task<PurchasingParts> GetAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Lo que hay en memoria para el documento (sin ir a la base).</summary>
    PurchasingParts Local(Guid documentId);

    void Add(object entity);

    void Remove(object entity);

    void ExpectVersion(object entity, uint version);

    /// <summary>Guarda lo pendiente (dentro de la emisión, con su transacción).</summary>
    Task SaveAsync(CancellationToken cancellationToken);

    Task<List<DocumentLink>> LinksAsync(Guid documentId, CancellationToken cancellationToken);

    Task<List<PurchaseApproval>> ApprovalsAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Líneas (con sus impuestos) de cualquier documento del esquema, para leerlas.</summary>
    Task<List<DocumentLine>> LinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken);

    /// <summary>Vínculos de una clase que salen de esas líneas de origen, de destinos emitidos y no anulados (salvo uno).</summary>
    Task<List<DocumentLink>> LinkedFromAsync(
        IReadOnlyCollection<Guid> sourceLineIds, string kind, Guid? excludeDocumentId, CancellationToken cancellationToken);

    /// <summary>Vencimiento y series de esas líneas, de cualquier documento.</summary>
    Task<Dictionary<Guid, ReceiptLine>> ReceiptLinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken);

    /// <summary>Si el proveedor ya tiene otro documento emitido y no anulado de ese tipo con ese número.</summary>
    Task<bool> SupplierNumberUsedAsync(Guid supplierId, string documentType, string number, Guid excludeDocumentId, CancellationToken cancellationToken);

    /// <summary>Tipo de un documento del esquema; <c>null</c> si no existe.</summary>
    Task<string?> TypeOfAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Quién creó el documento (columna <c>created_by</c>).</summary>
    Task<Guid?> CreatedByAsync(Guid documentId, CancellationToken cancellationToken);
}

/// <summary>El motor de documentos sobre el esquema de compras.</summary>
internal interface IPurchasingEngine
{
    Result<Document> CreateDraft(string documentType, DocumentHeader header);

    Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);

    Task<Result> DeleteDraftAsync(Document document, CancellationToken cancellationToken);

    Result<DocumentLink> Link(Document target, Guid lineId, Document source, Guid sourceLineId, string kind, decimal quantityBase);

    Task<IReadOnlyList<LinePending>> GetPendingAsync(Guid sourceDocumentId, string kind, CancellationToken cancellationToken);

    Task<Result> RecalculateAsync(Document document, CancellationToken cancellationToken);

    Task<Result<Document>> IssueAsync(Guid id, uint? expectedVersion, CancellationToken cancellationToken);

    Task<Result<Document>> TransitionAsync(
        Guid id, DocumentTrack track, string transition, string? reason, uint? expectedVersion, CancellationToken cancellationToken);
}

internal static class PurchasingStoreExtensions
{
    /// <summary>
    /// Lo recibido sin facturar ni devolver de cada línea de recepción, en la unidad base, contando solo documentos emitidos y
    /// no anulados. Solo lee el store: lo usan también los efectos de emisión (que no pueden depender del motor).
    /// </summary>
    public static async Task<Dictionary<Guid, decimal>> InvoiceablePendingAsync(
        this IPurchasingStore store, IReadOnlyCollection<Guid> receiptLineIds, CancellationToken cancellationToken)
    {
        var lines = await store.LinesAsync(receiptLineIds, cancellationToken);
        var invoiced = await store.LinkedFromAsync(receiptLineIds, DocumentLinkKinds.Invoice, null, cancellationToken);
        var returned = await store.LinkedFromAsync(receiptLineIds, DocumentLinkKinds.Return, null, cancellationToken);
        var done = invoiced.Concat(returned).GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.QuantityBase));
        return lines.ToDictionary(l => l.Id, l => Math.Max(l.QuantityBase - done.GetValueOrDefault(l.Id), 0m));
    }
}
