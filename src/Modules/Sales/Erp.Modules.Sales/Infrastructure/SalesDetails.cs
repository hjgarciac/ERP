using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Fiscal;
using Erp.Documents.Model;
using Erp.Modules.Sales.Application;
using Erp.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Infrastructure;

/// <summary>
/// Carga una sola vez por petición las tablas propias de ventas de cada documento y las deja seguidas en el
/// <see cref="SalesDbContext"/> (el mismo que usa el motor). Los pasos del cálculo y los efectos las leen de aquí: así ven
/// también lo que aún no se guardó (la vista previa) y lo que la emisión va a guardar.
/// </summary>
internal sealed class SalesDetails(SalesDbContext db) : ISalesStore, ICorrectedDocumentSource
{
    private readonly HashSet<Guid> _loaded = [];

    /// <summary>El motor vació el DbContext tras una falla: lo cargado ya no está seguido.</summary>
    public void Forget() => _loaded.Clear();

    public void ExpectVersion(object entity, uint version) => db.ExpectVersion(entity, version);

    /// <summary>Un documento nuevo, que aún no está en la base: no hay nada que cargar.</summary>
    public void MarkNew(Guid documentId) => _loaded.Add(documentId);

    public async Task<SalesParts> GetAsync(Guid documentId, CancellationToken cancellationToken)
    {
        if (_loaded.Add(documentId))
        {
            await db.ExecuteInTenantTransactionAsync(
                async ct =>
                {
                    await db.Terms.Where(t => t.Id == documentId).LoadAsync(ct);
                    await db.LineDetails.Where(d => d.DocumentId == documentId).LoadAsync(ct);
                    await db.LineComponents.Where(c => c.DocumentId == documentId).LoadAsync(ct);
                    await db.Corrections.Where(c => c.Id == documentId).LoadAsync(ct);
                    await db.ReturnLines.Where(r => r.DocumentId == documentId).LoadAsync(ct);
                    return 0;
                },
                cancellationToken);
        }

        return Local(documentId);
    }

    /// <summary>Lo que hay en memoria para el documento (sin ir a la base).</summary>
    public SalesParts Local(Guid documentId) => new(
        db.Terms.Local.FirstOrDefault(t => t.Id == documentId && db.Entry(t).State != EntityState.Deleted),
        db.LineDetails.Local.Where(d => d.DocumentId == documentId && db.Entry(d).State != EntityState.Deleted).ToDictionary(d => d.Id),
        db.LineComponents.Local.Where(c => c.DocumentId == documentId && db.Entry(c).State != EntityState.Deleted)
            .OrderBy(c => c.Position).ToLookup(c => c.LineId))
    {
        Correction = db.Corrections.Local.FirstOrDefault(c => c.Id == documentId && db.Entry(c).State != EntityState.Deleted),
        Returns = db.ReturnLines.Local.Where(r => r.DocumentId == documentId && db.Entry(r).State != EntityState.Deleted).ToDictionary(r => r.Id),
    };

    /// <summary>Quita lo de ventas de una línea (antes de reemplazarla o al borrarla).</summary>
    public void RemoveLine(Guid documentId, Guid lineId)
    {
        var parts = Local(documentId);
        if (parts.Details.TryGetValue(lineId, out var detail))
        {
            db.Remove(detail);
        }

        db.RemoveRange(parts.Components[lineId]);
        if (parts.Returns.TryGetValue(lineId, out var returned))
        {
            db.Remove(returned);
        }
    }

    public void Add(object entity) => db.Add(entity);

    /// <summary>Vínculos del documento con sus orígenes (de línea destino a línea origen).</summary>
    public Task<List<DocumentLink>> LinksAsync(Guid documentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Links.Where(l => l.DocumentId == documentId).ToListAsync(ct), cancellationToken);

    public Task<List<OrderReservation>> ReservationsAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Reservations.Where(r => r.DocumentId == orderId).ToListAsync(ct), cancellationToken);

    public Task<List<OrderReservation>> ReservationsOfLinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Reservations.Where(r => lineIds.Contains(r.LineId)).ToListAsync(ct), cancellationToken);

    public Task<List<SalesApproval>> ApprovalsAsync(Guid documentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Approvals.Where(a => a.DocumentId == documentId).ToListAsync(ct), cancellationToken);

    public Task<List<Installment>> InstallmentsAsync(Guid documentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Installments.Where(i => i.DocumentId == documentId).OrderBy(i => i.Number).ToListAsync(ct), cancellationToken);

    public async Task<List<DocumentLink>> LinksWithPendingAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var pending = db.ChangeTracker.Entries<DocumentLink>()
            .Where(e => e.State == EntityState.Added && e.Entity.DocumentId == documentId).Select(e => e.Entity).ToList();
        var stored = await LinksAsync(documentId, cancellationToken);
        return [.. stored.Concat(pending).DistinctBy(l => l.Id)];
    }

    public Task<List<DocumentLine>> LinesAsync(IReadOnlyCollection<Guid> lineIds, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Set<DocumentLine>().AsNoTracking().Include(l => l.Taxes).Where(l => lineIds.Contains(l.Id)).ToListAsync(ct),
            cancellationToken);

    public Task<List<(Guid InvoiceLineId, decimal QuantityBase, DocumentLine Line)>> CreditedAsync(
        IReadOnlyCollection<Guid> invoiceLineIds, Guid excludeNoteId, DateTimeOffset? issuedBefore, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var links = await db.Links.AsNoTracking()
                    .Where(l => invoiceLineIds.Contains(l.SourceLineId) && l.Kind == DocumentLinkKinds.Return && l.DocumentId != excludeNoteId)
                    .Join(
                        db.Documents.Where(d => d.DocumentType == Contracts.SalesDocumentTypes.CreditNote && d.IssuedAt != null &&
                                                d.VoidedAt == null && (issuedBefore == null || d.IssuedAt < issuedBefore)),
                        l => l.DocumentId,
                        d => d.Id,
                        (l, d) => l)
                    .ToListAsync(ct);
                var lineIds = links.Select(l => l.LineId).ToList();
                var lines = (await db.Set<DocumentLine>().AsNoTracking().Include(l => l.Taxes).Where(l => lineIds.Contains(l.Id)).ToListAsync(ct))
                    .ToDictionary(l => l.Id);
                return links.Select(l => (l.SourceLineId, l.QuantityBase, lines[l.LineId])).ToList();
            },
            cancellationToken);

    public Task<string?> TypeOfAsync(Guid documentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Documents.Where(d => d.Id == documentId).Select(d => d.DocumentType).FirstOrDefaultAsync(ct), cancellationToken);

    public Task<Guid?> FindCorrectedAsync(Guid documentId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Corrections.Where(c => c.Id == documentId).Select(c => (Guid?)c.InvoiceId).FirstOrDefaultAsync(ct), cancellationToken);

    public Task<int> CorrectionsOfAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Corrections.Where(c => c.InvoiceId == invoiceId)
                .Join(db.Documents.Where(d => d.IssuedAt != null && d.VoidedAt == null), c => c.Id, d => d.Id, (c, d) => c.Id)
                .CountAsync(ct),
            cancellationToken);

    public Task<List<ReturnCost>> ReturnedAsync(IReadOnlyCollection<Guid> invoiceLineIds, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.ReturnCosts.AsNoTracking().Where(c => invoiceLineIds.Contains(c.InvoiceLineId))
                .Join(db.Documents.Where(d => d.IssuedAt != null && d.VoidedAt == null), c => c.DocumentId, d => d.Id, (c, d) => c)
                .ToListAsync(ct),
            cancellationToken);

    public Task<int> ReceivedOfAsync(Guid creditNoteId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Links.Where(l => l.SourceDocumentId == creditNoteId && l.Kind == DocumentLinkKinds.Fulfill)
                .Join(db.Documents.Where(d => d.IssuedAt != null && d.VoidedAt == null), l => l.DocumentId, d => d.Id, (l, d) => d.Id)
                .Distinct()
                .CountAsync(ct),
            cancellationToken);

    /// <summary>Guarda lo pendiente con la transacción abierta del DbContext (la de la emisión).</summary>
    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public Task<bool> SourcesAllowDiscountAsync(Document document, decimal required, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var sourceIds = await db.Links.Where(l => l.DocumentId == document.Id).Select(l => l.SourceDocumentId).Distinct().ToListAsync(ct);
                if (sourceIds.Count == 0)
                {
                    return false;
                }

                foreach (var sourceId in sourceIds)
                {
                    var source = await db.Documents.AsNoTracking().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == sourceId, ct);
                    var global = await db.Terms.AsNoTracking().Where(t => t.Id == sourceId).Select(t => (decimal?)t.GlobalDiscountPercent)
                        .FirstOrDefaultAsync(ct) ?? 0m;
                    if (source is null || source.IsEditable || Discounts.MaxEffectivePercent(source, global) < required)
                    {
                        return false;
                    }
                }

                return true;
            },
            cancellationToken);
}
