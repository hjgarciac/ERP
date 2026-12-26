using System.Text.RegularExpressions;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Model;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Sales.Application;
using Erp.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Infrastructure;

/// <summary>Filtro de la lista de documentos.</summary>
/// <param name="Status"><c>draft</c>, <c>issued</c>, <c>cancelled</c>...; <c>null</c> = todos.</param>
/// <param name="Number">Ver <see cref="DocumentNumberSearch"/>; <c>null</c> = cualquiera.</param>
/// <param name="From">Fecha del documento desde (incluida); los borradores sin fecha quedan fuera.</param>
/// <param name="To">Fecha del documento hasta (incluida).</param>
internal sealed record SalesDocumentFilter(
    string Type, string? Status, Guid? BranchId, Guid? PartyId,
    DocumentNumberSearch? Number = null, DateOnly? From = null, DateOnly? To = null);

/// <summary>Listas y detalle, siempre dentro de las sucursales donde el usuario tiene el permiso de lectura del tipo.</summary>
internal sealed class SalesQueries(SalesDbContext db, SalesDetails details, IAccessControl access, IInventoryApi inventory, IPartiesApi parties)
{
    private static readonly Keyset<Document> Newest = Keyset.For<Document>().Unique(d => d.Id, descending: true);
    private static readonly Keyset<SalesApproval> NewestApprovals = Keyset.For<SalesApproval>().Unique(a => a.Id, descending: true);

    public async Task<CursorPage<(Document Document, uint Version)>> ListAsync(
        SalesDocumentFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(SalesAccess.ReadPermission(filter.Type), DataScopeKind.Branch, cancellationToken);

        // Con seguimiento: la versión (xmin) es una propiedad sombra.
        var query = db.Documents.IgnoreAutoIncludes().Where(d => d.DocumentType == filter.Type).WhereInScope(allowed, d => d.BranchId);
        query = filter.Status is null ? query : query.Where(d => d.Status == filter.Status);
        query = filter.BranchId is null ? query : query.Where(d => d.BranchId == filter.BranchId);
        query = filter.PartyId is null ? query : query.Where(d => d.PartyId == filter.PartyId);
        query = filter.From is null ? query : query.Where(d => d.DocumentDate >= filter.From);
        query = filter.To is null ? query : query.Where(d => d.DocumentDate <= filter.To);
        if (filter.Number is { } number)
        {
            var numbers = number.Numbers;
            query = numbers.Count == 0 ? query : query.Where(d => d.Number != null && numbers.Contains(d.Number.Value));
            query = number.Pattern is not { } pattern
                ? query
                : query.Where(d => d.NumberText != null && Regex.IsMatch(d.NumberText, pattern, RegexOptions.IgnoreCase));
        }

        var found = await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(Newest, page, ct), cancellationToken);
        return found.Map(d => (d, db.GetVersion(d)));
    }

    /// <summary>El documento con lo de ventas; <c>null</c> si no existe o el usuario no lo puede leer en su sucursal.</summary>
    public async Task<SalesDocumentView?> GetAsync(Document document, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(
            SalesAccess.ReadPermission(document.DocumentType), SalesAccess.Branch(document.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return null;
        }

        var parts = await details.GetAsync(document.Id, cancellationToken);
        var pending = document.DocumentType == Contracts.SalesDocumentTypes.Order && !document.IsEditable
            ? await PendingAsync(document.Id, cancellationToken)
            : null;
        var names = await parties.GetNamesAsync(
            [.. new[] { document.PartyId, parts.Terms?.SalespersonId }.OfType<Guid>()], cancellationToken);
        return new SalesDocumentView(
            document,
            db.GetVersion(document),
            parts,
            await details.InstallmentsAsync(document.Id, cancellationToken),
            await details.ApprovalsAsync(document.Id, cancellationToken),
            await details.LinksAsync(document.Id, cancellationToken),
            pending,
            document.IsEditable || document.DocumentType == Contracts.SalesDocumentTypes.Quote
                ? null
                : await inventory.FindLotsAsync(new StockSource(document.DocumentType, document.Id), cancellationToken),
            parts.Correction is { } correction
                ? await db.ExecuteInTenantTransactionAsync(
                    ct => db.Documents.IgnoreAutoIncludes().Where(d => d.Id == correction.InvoiceId).Select(d => d.NumberText).FirstOrDefaultAsync(ct),
                    cancellationToken)
                : null,
            document.PartyId is { } customer ? names.GetValueOrDefault(customer) : null,
            parts.Terms?.SalespersonId is { } salesperson ? names.GetValueOrDefault(salesperson) : null);
    }

    /// <summary>Lo que falta facturar de cada línea del pedido, en unidad base.</summary>
    public async Task<IReadOnlyList<LinePending>> PendingAsync(Guid orderId, CancellationToken cancellationToken) =>
        (await PendingByOrderAsync([orderId], cancellationToken)).GetValueOrDefault(orderId) ?? [];

    /// <summary>Cuánto se ha facturado de cada pedido emitido de la lista (ver <see cref="OrderInvoicing"/>).</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> InvoicingAsync(IEnumerable<Document> documents, CancellationToken cancellationToken)
    {
        var orders = documents.Where(d => d.DocumentType == Contracts.SalesDocumentTypes.Order && !d.IsEditable).Select(d => d.Id).ToList();
        if (orders.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var pending = await PendingByOrderAsync(orders, cancellationToken);
        return pending.Select(p => (p.Key, State: OrderInvoicing.Of(p.Value)))
            .Where(p => p.State is not null).ToDictionary(p => p.Key, p => p.State!);
    }

    /// <summary>
    /// Unidades de cada documento de la lista: la suma de las cantidades de sus líneas de producto, en la unidad de cada línea
    /// (los componentes de un kit no son líneas, así que no se cuentan dos veces). Una sola consulta para toda la página.
    /// </summary>
    /// <summary>El nombre de los clientes de una página de documentos, en una sola consulta.</summary>
    public async Task<IReadOnlyDictionary<Guid, PartyName>> CustomersAsync(IEnumerable<Document> documents, CancellationToken cancellationToken)
    {
        var ids = documents.Select(d => d.PartyId).OfType<Guid>().Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<Guid, PartyName>() : await parties.GetNamesAsync(ids, cancellationToken);
    }

    /// <summary>El vencimiento (la última cuota) de los documentos de una página vendidos a crédito o en cuotas.</summary>
    public async Task<IReadOnlyDictionary<Guid, DateOnly>> DueDatesAsync(IEnumerable<Document> documents, CancellationToken cancellationToken)
    {
        var ids = documents.Where(d => !d.IsEditable).Select(d => d.Id).ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, DateOnly>();
        }

        // De contado también queda una cuota (vence el mismo día): no es un vencimiento que mostrar.
        return await db.ExecuteInTenantTransactionAsync(
            ct => db.Installments.AsNoTracking()
                .Where(i => ids.Contains(i.DocumentId) && db.Terms.Any(t => t.Id == i.DocumentId && t.PaymentKind != PaymentKind.Cash))
                .GroupBy(i => i.DocumentId).Select(g => new { g.Key, Due = g.Max(i => i.DueDate) })
                .ToDictionaryAsync(g => g.Key, g => g.Due, ct),
            cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> UnitsAsync(IEnumerable<Document> documents, CancellationToken cancellationToken)
    {
        var ids = documents.Select(d => d.Id).ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        return await db.ExecuteInTenantTransactionAsync(
            ct => db.Set<DocumentLine>().AsNoTracking().Where(l => ids.Contains(l.DocumentId) && l.Kind == DocumentLineKind.Item)
                .GroupBy(l => l.DocumentId).Select(g => new { g.Key, Units = g.Sum(l => l.Quantity) })
                .ToDictionaryAsync(g => g.Key, g => g.Units, ct),
            cancellationToken);
    }

    /// <summary>Lo pendiente de varios pedidos con tres consultas, sin importar cuántos sean.</summary>
    private async Task<Dictionary<Guid, IReadOnlyList<LinePending>>> PendingByOrderAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        var orderLines = await db.ExecuteInTenantTransactionAsync(
            ct => db.Set<DocumentLine>().AsNoTracking().Where(l => orderIds.Contains(l.DocumentId) && l.Kind == DocumentLineKind.Item)
                .Select(l => new { l.Id, l.DocumentId, l.LineNumber, l.QuantityBase }).ToListAsync(ct),
            cancellationToken);
        var lines = orderLines.Select(l => l.Id).ToList();
        var invoiced = await db.ExecuteInTenantTransactionAsync(
            ct => db.Links.Where(l => lines.Contains(l.SourceLineId) && l.Kind == DocumentLinkKinds.Invoice)
                .Join(db.Documents.Where(d => d.IssuedAt != null && d.VoidedAt == null), l => l.DocumentId, d => d.Id, (l, d) => l)
                .GroupBy(l => l.SourceLineId)
                .Select(g => new { g.Key, Quantity = g.Sum(l => l.QuantityBase) })
                .ToDictionaryAsync(g => g.Key, g => g.Quantity, ct),
            cancellationToken);
        return orderLines.GroupBy(l => l.DocumentId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<LinePending>)
            [
                .. g.OrderBy(l => l.LineNumber).Select(l => new LinePending(l.Id, l.LineNumber, l.QuantityBase, invoiced.GetValueOrDefault(l.Id))),
            ]);
    }

    /// <summary>Solicitudes de aprobación de las sucursales donde el usuario puede aprobar esa clase.</summary>
    public async Task<CursorPage<SalesApproval>> ListApprovalsAsync(
        ApprovalKind kind, ApprovalStatus? status, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(SalesAccess.ApprovePermission(kind), DataScopeKind.Branch, cancellationToken);
        var documents = db.Documents.WhereInScope(allowed, d => d.BranchId).Select(d => d.Id);
        var query = db.Approvals.Where(a => a.Kind == kind && documents.Contains(a.DocumentId));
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

    public Task<SalesApproval?> FindApprovalAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Approvals.FirstOrDefaultAsync(a => a.Id == id, ct), cancellationToken);

    public uint VersionOf(object entity) => db.GetVersion(entity);
}
