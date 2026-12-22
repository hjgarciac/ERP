using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Purchasing.Application;
using Erp.Modules.Purchasing.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Purchasing.Infrastructure;

/// <summary>
/// Carga una sola vez por petición las tablas propias de compras de cada documento y las deja seguidas en el
/// <see cref="PurchasingDbContext"/> (el mismo que usa el motor): los efectos ven lo que la emisión va a guardar.
/// </summary>
internal sealed class PurchasingStore(PurchasingDbContext db) : IPurchasingStore
{
    private readonly HashSet<Guid> _loaded = [];

    public void MarkNew(Guid documentId) => _loaded.Add(documentId);

    public void Forget() => _loaded.Clear();

    public async Task<PurchasingParts> GetAsync(Guid documentId, CancellationToken cancellationToken)
    {
        if (_loaded.Add(documentId))
        {
            await db.ExecuteInTenantTransactionAsync(
                async ct =>
                {
                    await db.References.Where(r => r.Id == documentId).LoadAsync(ct);
                    await db.ReceiptLines.Where(r => r.DocumentId == documentId).LoadAsync(ct);
                    return 0;
                },
                cancellationToken);
        }

        return Local(documentId);
    }

    public PurchasingParts Local(Guid documentId) => new(
        db.References.Local.FirstOrDefault(r => r.Id == documentId && db.Entry(r).State != EntityState.Deleted),
        db.ReceiptLines.Local.Where(r => r.DocumentId == documentId && db.Entry(r).State != EntityState.Deleted).ToDictionary(r => r.Id));

    public void Add(object entity) => db.Add(entity);

    public void Remove(object entity) => db.Remove(entity);

    public void ExpectVersion(object entity, uint version) => db.ExpectVersion(entity, version);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public async Task<List<DocumentLink>> LinksAsync(Guid documentId, CancellationToken cancellationToken)
    {
        // También los de un borrador que aún no se guardó (al emitir uno recién armado).
        var pending = db.ChangeTracker.Entries<DocumentLink>()
            .Where(e => e.State == EntityState.Added && e.Entity.DocumentId == documentId).Select(e => e.Entity).ToList();
        var stored = await db.ExecuteInTenantTransactionAsync(
            ct => db.Links.AsNoTracking().Where(l => l.DocumentId == documentId).ToListAsync(ct), cancellationToken);
        return [.. stored.Concat(pending).DistinctBy(l => l.Id)];
    }

    public Task<List<PurchaseApproval>> ApprovalsAsync(Guid documentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Approvals.Where(a => a.DocumentId == documentId).OrderBy(a => a.RequestedAt).ToListAsync(ct), cancellationToken);

    public Task<List<DocumentLine>> LinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Set<DocumentLine>().AsNoTracking().Include(l => l.Taxes).Where(l => lineIds.Contains(l.Id)).ToListAsync(ct),
            cancellationToken);

    public Task<List<DocumentLink>> LinkedFromAsync(
        IReadOnlyCollection<Guid> sourceLineIds, string kind, Guid? excludeDocumentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Links.AsNoTracking()
                .Where(l => sourceLineIds.Contains(l.SourceLineId) && l.Kind == kind && l.DocumentId != excludeDocumentId)
                .Join(db.Documents.Where(d => d.IssuedAt != null && d.VoidedAt == null), l => l.DocumentId, d => d.Id, (l, d) => l)
                .ToListAsync(ct),
            cancellationToken);

    public Task<Dictionary<Guid, ReceiptLine>> ReceiptLinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.ReceiptLines.AsNoTracking().Where(r => lineIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct), cancellationToken);

    public Task<bool> SupplierNumberUsedAsync(
        Guid supplierId, string documentType, string number, Guid excludeDocumentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.References.AsNoTracking()
                .Where(r => r.SupplierNumber == number && r.Id != excludeDocumentId)
                .Join(
                    db.Documents.Where(d => d.PartyId == supplierId && d.DocumentType == documentType && d.IssuedAt != null && d.VoidedAt == null),
                    r => r.Id,
                    d => d.Id,
                    (r, d) => r.Id)
                .AnyAsync(ct),
            cancellationToken);

    public Task<string?> TypeOfAsync(Guid documentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Documents.Where(d => d.Id == documentId).Select(d => (string?)d.DocumentType).FirstOrDefaultAsync(ct), cancellationToken);

    public Task<Guid?> CreatedByAsync(Guid documentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Documents.AsNoTracking().Where(d => d.Id == documentId)
                .Select(d => (Guid?)EF.Property<Guid>(d, AuditColumns.CreatedBy)).FirstOrDefaultAsync(ct),
            cancellationToken);
}

internal sealed class PurchasingEngine(DocumentEngine<PurchasingDbContext> engine) : IPurchasingEngine
{
    public Result<Document> CreateDraft(string documentType, DocumentHeader header) => engine.CreateDraft(documentType, header);

    public Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken) => engine.FindAsync(id, cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => engine.SaveAsync(cancellationToken);

    public Task<Result> DeleteDraftAsync(Document document, CancellationToken cancellationToken) =>
        engine.DeleteDraftAsync(document, cancellationToken);

    public Result<DocumentLink> Link(Document target, Guid lineId, Document source, Guid sourceLineId, string kind, decimal quantityBase) =>
        engine.Link(target, lineId, source, sourceLineId, kind, quantityBase);

    public Task<IReadOnlyList<LinePending>> GetPendingAsync(Guid sourceDocumentId, string kind, CancellationToken cancellationToken) =>
        engine.GetPendingAsync(sourceDocumentId, kind, cancellationToken);

    public async Task<Result> RecalculateAsync(Document document, CancellationToken cancellationToken)
    {
        var calculated = await engine.RecalculateAsync(document, cancellationToken);
        return calculated.IsSuccess ? Result.Success() : Result.Failure(calculated.Error);
    }

    public Task<Result<Document>> IssueAsync(Guid id, uint? expectedVersion, CancellationToken cancellationToken) =>
        engine.IssueAsync(id, expectedVersion, cancellationToken);

    public Task<Result<Document>> TransitionAsync(
        Guid id, DocumentTrack track, string transition, string? reason, uint? expectedVersion, CancellationToken cancellationToken) =>
        engine.TransitionAsync(id, track, transition, reason, expectedVersion, cancellationToken);
}
