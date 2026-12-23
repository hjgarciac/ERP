using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Purchasing.Application;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Purchasing.Infrastructure;

/// <summary>Filtro de la lista de documentos.</summary>
/// <param name="Status"><c>draft</c>, <c>issued</c>, <c>closed</c>, <c>cancelled</c>; <c>null</c> = todos.</param>
/// <param name="From">Fecha del documento desde (incluida); los borradores sin fecha quedan fuera.</param>
internal sealed record PurchasingDocumentFilter(
    string Type, string? Status, Guid? BranchId, Guid? SupplierId, DateOnly? From = null, DateOnly? To = null);

/// <summary>Cuánto se pidió y cuánto se ha recibido de una orden, sumando sus líneas en la unidad base.</summary>
internal sealed record ReceivingProgress(decimal Ordered, decimal Received, int PendingLines);

/// <summary>Listas y detalle, siempre dentro de las sucursales donde el usuario tiene el permiso de lectura del tipo.</summary>
internal sealed class PurchasingQueries(
    PurchasingDbContext db, IPurchasingStore store, PurchaseFlows flows, IAccessControl access, IPartiesApi parties)
{
    private static readonly Keyset<Document> Newest = Keyset.For<Document>().Unique(d => d.Id, descending: true);
    private static readonly Keyset<PurchaseApproval> NewestApprovals = Keyset.For<PurchaseApproval>().Unique(a => a.Id, descending: true);

    public async Task<CursorPage<(Document Document, uint Version)>> ListAsync(
        PurchasingDocumentFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(PurchasingAccess.ReadPermission(filter.Type), DataScopeKind.Branch, cancellationToken);

        // Con seguimiento: la versión (xmin) es una propiedad sombra.
        var query = db.Documents.IgnoreAutoIncludes().Where(d => d.DocumentType == filter.Type).WhereInScope(allowed, d => d.BranchId);
        query = filter.Status is null ? query : query.Where(d => d.Status == filter.Status);
        query = filter.BranchId is null ? query : query.Where(d => d.BranchId == filter.BranchId);
        query = filter.SupplierId is null ? query : query.Where(d => d.PartyId == filter.SupplierId);
        query = filter.From is null ? query : query.Where(d => d.DocumentDate >= filter.From);
        query = filter.To is null ? query : query.Where(d => d.DocumentDate <= filter.To);
        var found = await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(Newest, page, ct), cancellationToken);
        return found.Map(d => (d, db.GetVersion(d)));
    }

    /// <summary>
    /// Órdenes emitidas (ni cerradas ni anuladas) con algo por recibir, de las sucursales donde el usuario puede recibir. Las
    /// más nuevas primero.
    /// </summary>
    public async Task<CursorPage<(Document Document, uint Version)>> PendingReceiptsAsync(
        Guid? branchId, Guid? supplierId, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(PurchasingPermissions.ReceiptCreate, DataScopeKind.Branch, cancellationToken);
        var received = db.Links.Where(k => k.Kind == DocumentLinkKinds.Fulfill)
            .Join(db.Documents.Where(t => t.IssuedAt != null && t.VoidedAt == null), k => k.DocumentId, t => t.Id, (k, t) => k);
        var lines = db.Set<DocumentLine>();
        var query = db.Documents.IgnoreAutoIncludes()
            .Where(d => d.DocumentType == PurchasingDocumentTypes.Order && d.Status == DocumentStates.Issued)
            .WhereInScope(allowed, d => d.BranchId)
            .Where(d => lines.Any(l => l.DocumentId == d.Id && l.Kind == DocumentLineKind.Item &&
                                       l.QuantityBase > (received.Where(k => k.SourceLineId == l.Id).Sum(k => (decimal?)k.QuantityBase) ?? 0m)));
        query = branchId is null ? query : query.Where(d => d.BranchId == branchId);
        query = supplierId is null ? query : query.Where(d => d.PartyId == supplierId);
        var found = await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(Newest, page, ct), cancellationToken);
        return found.Map(d => (d, db.GetVersion(d)));
    }

    /// <summary>Lo pedido y lo recibido de cada orden emitida de la lista, con dos consultas para toda la página.</summary>
    public async Task<IReadOnlyDictionary<Guid, ReceivingProgress>> ReceivingAsync(IEnumerable<Document> documents, CancellationToken cancellationToken)
    {
        var orders = documents.Where(d => d.DocumentType == PurchasingDocumentTypes.Order && !d.IsEditable).Select(d => d.Id).ToList();
        if (orders.Count == 0)
        {
            return new Dictionary<Guid, ReceivingProgress>();
        }

        var orderLines = await db.ExecuteInTenantTransactionAsync(
            ct => db.Set<DocumentLine>().AsNoTracking().Where(l => orders.Contains(l.DocumentId) && l.Kind == DocumentLineKind.Item)
                .Select(l => new { l.Id, l.DocumentId, l.QuantityBase }).ToListAsync(ct),
            cancellationToken);
        var received = (await store.LinkedFromAsync([.. orderLines.Select(l => l.Id)], DocumentLinkKinds.Fulfill, null, cancellationToken))
            .GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.QuantityBase));
        return orderLines.GroupBy(l => l.DocumentId).ToDictionary(
            g => g.Key,
            g => new ReceivingProgress(
                g.Sum(l => l.QuantityBase),
                g.Sum(l => Math.Min(received.GetValueOrDefault(l.Id), l.QuantityBase)),
                g.Count(l => l.QuantityBase > received.GetValueOrDefault(l.Id))));
    }

    /// <summary>
    /// Cuántas unidades lleva cada documento de la página: la suma de sus líneas de artículo en unidad base (una caja de 12 cuenta
    /// 12), en una sola consulta. Los que no tienen líneas no vienen.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>> QuantitiesAsync(IEnumerable<Document> documents, CancellationToken cancellationToken)
    {
        var ids = documents.Select(d => d.Id).ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        var totals = await db.ExecuteInTenantTransactionAsync(
            ct => db.Set<DocumentLine>().AsNoTracking().Where(l => ids.Contains(l.DocumentId) && l.Kind == DocumentLineKind.Item)
                .GroupBy(l => l.DocumentId).Select(g => new { g.Key, Quantity = g.Sum(l => l.QuantityBase) }).ToListAsync(ct),
            cancellationToken);
        return totals.ToDictionary(t => t.Key, t => t.Quantity);
    }

    /// <summary>El nombre de los proveedores de una página de documentos, en una sola consulta.</summary>
    public async Task<IReadOnlyDictionary<Guid, PartyName>> SuppliersAsync(IEnumerable<Document> documents, CancellationToken cancellationToken)
    {
        var ids = documents.Select(d => d.PartyId).OfType<Guid>().Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<Guid, PartyName>() : await parties.GetNamesAsync(ids, cancellationToken);
    }

    /// <summary>El documento con lo de compras; <c>null</c> si el usuario no lo puede leer en su sucursal.</summary>
    public async Task<PurchasingDocumentView?> GetAsync(Document document, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(
            PurchasingAccess.ReadPermission(document.DocumentType), PurchasingAccess.Branch(document.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return null;
        }

        var parts = await store.GetAsync(document.Id, cancellationToken);
        IReadOnlyList<LinePending>? pending = null;
        if (!document.IsEditable)
        {
            pending = document.DocumentType switch
            {
                PurchasingDocumentTypes.Order => await PendingAsync(document, DocumentLinkKinds.Fulfill, cancellationToken),
                PurchasingDocumentTypes.Requisition => await PendingAsync(document, DocumentLinkKinds.Convert, cancellationToken),
                PurchasingDocumentTypes.Receipt => await PendingAsync(document, DocumentLinkKinds.Invoice, cancellationToken),
                _ => null,
            };
        }

        var costs = document.DocumentType == PurchasingDocumentTypes.Receipt || PurchasingDocumentTypes.IsBill(document.DocumentType)
            ? await db.ExecuteInTenantTransactionAsync(ct => db.ReceiptCosts.AsNoTracking().Where(c => c.DocumentId == document.Id).ToListAsync(ct), cancellationToken)
            : [];
        var matches = PurchasingDocumentTypes.IsBill(document.DocumentType)
            ? await db.ExecuteInTenantTransactionAsync(ct => db.Matches.AsNoTracking().Where(m => m.DocumentId == document.Id).ToListAsync(ct), cancellationToken)
            : [];
        return new PurchasingDocumentView(
            document,
            db.GetVersion(document),
            parts,
            document.DocumentType == PurchasingDocumentTypes.Order ? await store.ApprovalsAsync(document.Id, cancellationToken) : [],
            await store.LinksAsync(document.Id, cancellationToken),
            pending,
            costs,
            matches,
            parts.Reference?.CorrectedDocumentId is { } corrected
                ? await db.ExecuteInTenantTransactionAsync(
                    ct => db.Documents.IgnoreAutoIncludes().Where(d => d.Id == corrected).Select(d => d.NumberText).FirstOrDefaultAsync(ct),
                    cancellationToken)
                : null,
            document.PartyId is { } partyId ? (await parties.GetNamesAsync([partyId], cancellationToken)).GetValueOrDefault(partyId) : null);
    }

    /// <summary>Lo que queda de cada línea para esa clase de vínculo, en unidad base.</summary>
    private async Task<IReadOnlyList<LinePending>> PendingAsync(Document source, string kind, CancellationToken cancellationToken)
    {
        var ordered = source.Lines.ToDictionary(l => l.Id, l => l.QuantityBase);
        return [.. (await flows.PendingAsync(source, kind, cancellationToken))
            .Select(p => new LinePending(p.SourceLineId, p.LineNumber, ordered[p.SourceLineId], ordered[p.SourceLineId] - p.PendingBase))];
    }

    /// <summary>Solicitudes de aprobación de órdenes de las sucursales donde el usuario puede aprobar.</summary>
    public async Task<CursorPage<PurchaseApproval>> ListApprovalsAsync(
        PurchaseApprovalStatus? status, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(PurchasingPermissions.OrderApprove, DataScopeKind.Branch, cancellationToken);
        var documents = db.Documents.WhereInScope(allowed, d => d.BranchId).Select(d => d.Id);
        var query = db.Approvals.Where(a => documents.Contains(a.DocumentId));
        query = status is null ? query : query.Where(a => a.Status == status);
        return await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(NewestApprovals, page, ct), cancellationToken);
    }

    /// <summary>Los documentos de esas aprobaciones, en una consulta (encabezado, sin líneas).</summary>
    public async Task<IReadOnlyDictionary<Guid, Document>> DocumentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? new Dictionary<Guid, Document>()
            : await db.ExecuteInTenantTransactionAsync(
                ct => db.Documents.AsNoTracking().IgnoreAutoIncludes().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct),
                cancellationToken);

    public Task<PurchaseApproval?> FindApprovalAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Approvals.FirstOrDefaultAsync(a => a.Id == id, ct), cancellationToken);

    public uint VersionOf(object entity) => db.GetVersion(entity);
}
