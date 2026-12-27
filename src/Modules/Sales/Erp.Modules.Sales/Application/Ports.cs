using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Lo propio de ventas de un documento.</summary>
internal sealed record SalesParts(
    SalesTerms? Terms,
    IReadOnlyDictionary<Guid, SalesLineDetail> Details,
    ILookup<Guid, SalesLineComponent> Components)
{
    public decimal GlobalDiscountPercent => Terms?.GlobalDiscountPercent ?? 0m;

    /// <summary>Factura y motivo, si es una nota crédito o débito.</summary>
    public CorrectionReference? Correction { get; init; }

    /// <summary>Qué pasa con la mercancía de cada línea, si es una nota crédito.</summary>
    public IReadOnlyDictionary<Guid, ReturnLine> Returns { get; init; } = new Dictionary<Guid, ReturnLine>();
}

/// <summary>Todo lo de un documento de venta, para mostrarlo.</summary>
internal sealed record SalesDocumentView(
    Document Document,
    uint Version,
    SalesParts Parts,
    IReadOnlyList<Installment> Installments,
    IReadOnlyList<SalesApproval> Approvals,
    IReadOnlyList<DocumentLink> Links,
    IReadOnlyList<LinePending>? Pending,
    IReadOnlyList<Erp.Modules.Inventory.Contracts.SourceLot>? Lots = null,
    string? CorrectedNumber = null,
    Erp.Modules.Parties.Contracts.PartyName? Customer = null,
    Erp.Modules.Parties.Contracts.PartyName? Salesperson = null);

/// <summary>
/// Las tablas propias de ventas, en la misma unidad de trabajo que el motor de documentos: los pasos del cálculo y los efectos
/// leen de aquí lo que aún no se guardó (vista previa) y lo que la emisión va a guardar.
/// </summary>
internal interface ISalesStore
{
    /// <summary>Un documento nuevo, que aún no está en la base: no hay nada que cargar.</summary>
    void MarkNew(Guid documentId);

    /// <summary>El motor vació la unidad de trabajo tras una falla: hay que volver a cargar.</summary>
    void Forget();

    /// <summary>Carga una vez por petición lo de ventas del documento y lo devuelve.</summary>
    Task<SalesParts> GetAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Lo que hay en memoria para el documento (sin ir a la base).</summary>
    SalesParts Local(Guid documentId);

    /// <summary>Quita lo de ventas de una línea (antes de reemplazarla).</summary>
    void RemoveLine(Guid documentId, Guid lineId);

    void Add(object entity);

    void ExpectVersion(object entity, uint version);

    /// <summary>Guarda lo pendiente (dentro de la emisión, con su transacción).</summary>
    Task SaveAsync(CancellationToken cancellationToken);

    Task<List<DocumentLink>> LinksAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Tipo de un documento del esquema; <c>null</c> si no existe.</summary>
    Task<string?> TypeOfAsync(Guid documentId, CancellationToken cancellationToken);

    Task<List<OrderReservation>> ReservationsAsync(Guid orderId, CancellationToken cancellationToken);

    Task<List<OrderReservation>> ReservationsOfLinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken);

    Task<List<SalesApproval>> ApprovalsAsync(Guid documentId, CancellationToken cancellationToken);

    Task<List<Installment>> InstallmentsAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>
    /// Si todos los orígenes vinculados (emitidos) ya tenían al menos ese descuento: lo aprobó quien los emitió, así que el
    /// documento que sale de ellos no se vuelve a aprobar.
    /// </summary>
    Task<bool> SourcesAllowDiscountAsync(Document document, decimal required, CancellationToken cancellationToken);

    /// <summary>Vínculos del documento, también los que aún no se guardan (los de un borrador recién creado).</summary>
    Task<List<DocumentLink>> LinksWithPendingAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Líneas (con sus impuestos) de cualquier documento, para leerlas.</summary>
    Task<List<DocumentLine>> LinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken);

    /// <summary>
    /// Lo que otras notas crédito emitidas y no anuladas ya acreditaron de esas líneas de factura: la línea de la nota (con sus
    /// impuestos) y cuánto devuelve de la línea de la factura. Con <paramref name="issuedBefore"/>, solo las emitidas antes.
    /// </summary>
    Task<List<(Guid InvoiceLineId, decimal QuantityBase, DocumentLine Line)>> CreditedAsync(
        IReadOnlyCollection<Guid> invoiceLineIds, Guid excludeNoteId, DateTimeOffset? issuedBefore, CancellationToken cancellationToken);

    /// <summary>Notas crédito o débito emitidas y no anuladas que corrigen la factura.</summary>
    Task<int> CorrectionsOfAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>Lo que devoluciones emitidas ya recibieron (o dieron de merma) de esas líneas de factura, por lote y serie.</summary>
    Task<List<ReturnCost>> ReturnedAsync(IReadOnlyCollection<Guid> invoiceLineIds, CancellationToken cancellationToken);

    /// <summary>Devoluciones emitidas que recibieron mercancía de la nota crédito.</summary>
    Task<int> ReceivedOfAsync(Guid creditNoteId, CancellationToken cancellationToken);
}

/// <summary>El motor de documentos sobre el esquema de ventas.</summary>
internal interface ISalesEngine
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
