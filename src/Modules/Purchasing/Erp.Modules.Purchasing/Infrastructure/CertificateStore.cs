using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Model;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Purchasing.Application;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Purchasing.Infrastructure;

internal sealed class CertificateStore(PurchasingDbContext db, ITenantContext tenant) : ICertificateStore
{
    public void Add(WithholdingCertificate certificate, IReadOnlyList<WithholdingCertificateLine> lines)
    {
        db.Add(certificate);
        db.AddRange(lines);
    }

    public async Task<IReadOnlyList<CertificateSource>> SourcesAsync(
        IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken) =>
        await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var documents = await db.Documents.IgnoreAutoIncludes().AsNoTracking().Include(d => d.Taxes)
                    .Where(d => documentIds.Contains(d.Id)).ToListAsync(ct);
                var references = await db.References.AsNoTracking().Where(r => documentIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
                return documents.ConvertAll(d => new CertificateSource(d, references.GetValueOrDefault(d.Id)));
            },
            cancellationToken);

    public async Task<IReadOnlyList<WithholdingCertificateLine>> LinesAsync(Guid certificateId, CancellationToken cancellationToken)
    {
        var stored = db.CertificateLines.Local.Where(l => l.DocumentId == certificateId).ToList();
        if (stored.Count == 0)
        {
            stored = await db.ExecuteInTenantTransactionAsync(
                ct => db.CertificateLines.AsNoTracking().Where(l => l.DocumentId == certificateId).ToListAsync(ct), cancellationToken);
        }

        return [.. stored.OrderBy(l => l.LineNumber)];
    }

    public async Task<IReadOnlyCollection<Guid>> LockAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken)
    {
        // Siempre en el mismo orden: dos comprobantes con las mismas facturas no se bloquean entre sí.
        var ids = documentIds.Order().ToArray();
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM purchasing.document WHERE tenant_id = {tenant.TenantId} AND id = ANY({ids}) ORDER BY id FOR UPDATE", cancellationToken);
        return await db.Documents.Where(d => ids.Contains(d.Id) && d.IssuedAt != null && d.VoidedAt == null).Select(d => d.Id)
            .ToListAsync(cancellationToken);
    }

    public Task<CertificateTaken?> FindActiveAsync(
        IReadOnlyCollection<Guid> documentIds, string? taxCode, CancellationToken cancellationToken) =>
        db.CertificateLines.Where(l => documentIds.Contains(l.SourceDocumentId) && (taxCode == null || l.TaxCode == taxCode))
            .Join(
                db.Documents.Where(d => d.IssuedAt != null && d.VoidedAt == null), l => l.DocumentId, d => d.Id,
                (l, d) => new CertificateTaken(l.SourceDocumentId, d.NumberText))
            .FirstOrDefaultAsync(cancellationToken);
}

/// <summary>Filtro de la lista de comprobantes.</summary>
internal sealed record CertificateFilter(
    string? Status, Guid? BranchId, Guid? SupplierId, string? TaxCode, DateOnly? From, DateOnly? To);

/// <summary>Comprobante con su retención.</summary>
internal sealed record CertificateRow(Document Document, uint Version, string TaxCode);

/// <summary>Documento con retenciones por certificar.</summary>
/// <param name="TaxCodes">Las que faltan.</param>
internal sealed record PendingCertificateRow(Document Document, SupplierReference? Reference, IReadOnlyList<string> TaxCodes);

/// <summary>Listas de comprobantes y de lo que falta por certificar, en las sucursales donde el usuario tiene el permiso.</summary>
internal sealed class CertificateQueries(
    PurchasingDbContext db, IAccessControl access, IWithholdingCertificates certificates, IPartiesApi parties)
{
    private static readonly Keyset<Document> Newest = Keyset.For<Document>().Unique(d => d.Id, descending: true);

    public async Task<CursorPage<CertificateRow>> ListAsync(CertificateFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(PurchasingPermissions.CertificateRead, DataScopeKind.Branch, cancellationToken);

        // Con seguimiento: la versión (xmin) es una propiedad sombra.
        var query = db.Documents.IgnoreAutoIncludes()
            .Where(d => d.DocumentType == PurchasingDocumentTypes.WithholdingCertificate && d.IssuedAt != null)
            .WhereInScope(allowed, d => d.BranchId);
        query = filter.Status is null ? query : query.Where(d => d.Status == filter.Status);
        query = filter.BranchId is null ? query : query.Where(d => d.BranchId == filter.BranchId);
        query = filter.SupplierId is null ? query : query.Where(d => d.PartyId == filter.SupplierId);
        query = filter.TaxCode is null ? query : query.Where(d => db.Certificates.Any(c => c.Id == d.Id && c.TaxCode == filter.TaxCode));
        query = filter.From is null ? query : query.Where(d => d.DocumentDate >= filter.From);
        query = filter.To is null ? query : query.Where(d => d.DocumentDate <= filter.To);
        return await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var found = await query.ToCursorPageAsync(Newest, page, ct);
                var ids = found.Items.Select(d => d.Id).ToList();
                var taxes = await db.Certificates.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.TaxCode, ct);
                return found.Map(d => new CertificateRow(d, db.GetVersion(d), taxes[d.Id]));
            },
            cancellationToken);
    }

    /// <summary>Facturas, documentos soporte y notas emitidos con alguna retención que aún no está en un comprobante vigente.</summary>
    public async Task<CursorPage<PendingCertificateRow>> ListPendingAsync(
        Guid? branchId, Guid? supplierId, string? taxCode, PageRequest page, CancellationToken cancellationToken)
    {
        var taxes = await certificates.TaxesByCompanyAsync(cancellationToken);
        var companies = taxes.Keys.ToList();
        var codes = taxes.Values.SelectMany(t => t).Select(t => t.Code).Where(c => taxCode is null || c == taxCode).Distinct().ToList();
        var allowed = await access.GetAllowedScopesAsync(PurchasingPermissions.CertificateCreate, DataScopeKind.Branch, cancellationToken);
        var certified = db.CertificateLines.Join(
            db.Documents.Where(d => d.IssuedAt != null && d.VoidedAt == null), l => l.DocumentId, d => d.Id, (l, d) => new { l.SourceDocumentId, l.TaxCode });
        var types = PurchasingDocumentTypes.Withheld;
        var query = db.Documents.IgnoreAutoIncludes().AsNoTracking().Include(d => d.Taxes)
            .Where(d => types.Contains(d.DocumentType) && companies.Contains(d.CompanyId) && d.IssuedAt != null && d.VoidedAt == null)
            .Where(d => d.Taxes.Any(t => t.IsWithholding && t.Amount != 0 && codes.Contains(t.TaxCode) &&
                                         !certified.Any(c => c.SourceDocumentId == d.Id && c.TaxCode == t.TaxCode)))
            .WhereInScope(allowed, d => d.BranchId);
        query = branchId is null ? query : query.Where(d => d.BranchId == branchId);
        query = supplierId is null ? query : query.Where(d => d.PartyId == supplierId);
        return await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var found = await query.ToCursorPageAsync(Newest, page, ct);
                var ids = found.Items.Select(d => d.Id).ToList();
                var done = (await certified.Where(c => ids.Contains(c.SourceDocumentId)).ToListAsync(ct)).ToLookup(c => c.SourceDocumentId, c => c.TaxCode);
                var references = await db.References.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
                return found.Map(d => new PendingCertificateRow(
                    d,
                    references.GetValueOrDefault(d.Id),
                    [
                        .. d.Taxes.Where(t => t.IsWithholding && t.Amount != 0 && codes.Contains(t.TaxCode)).Select(t => t.TaxCode).Distinct()
                            .Except(done[d.Id]).Order(StringComparer.Ordinal),
                    ]));
            },
            cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, PartyName>> SuppliersAsync(IEnumerable<Document> documents, CancellationToken cancellationToken)
    {
        var ids = documents.Select(d => d.PartyId).OfType<Guid>().Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<Guid, PartyName>() : await parties.GetNamesAsync(ids, cancellationToken);
    }

    public uint VersionOf(Document document) => db.GetVersion(document);
}
