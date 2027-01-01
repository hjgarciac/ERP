using Erp.BuildingBlocks.Persistence;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Purchasing.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Purchasing.Infrastructure;

/// <summary>Cómo identifica el proveedor cada documento de compra y qué factura corrigen sus notas, para los reportes legales.</summary>
internal sealed class PurchasingFiscalDetails(PurchasingDbContext db) : IFiscalDocumentDetailSource
{
    public Task<IReadOnlyDictionary<Guid, FiscalDocumentDetails>> FindAsync(
        IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => ReadAsync(db, documentIds, ct), cancellationToken);

    /// <summary>Dentro de la transacción de lectura de quien llama.</summary>
    internal static async Task<IReadOnlyDictionary<Guid, FiscalDocumentDetails>> ReadAsync(
        PurchasingDbContext db, IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken)
    {
        var references = await db.References.AsNoTracking().Where(r => documentIds.Contains(r.Id)).ToListAsync(cancellationToken);
        var correctedIds = references.Select(r => r.CorrectedDocumentId).OfType<Guid>().Distinct().ToList();
        var corrected = await db.Documents.AsNoTracking().Where(d => correctedIds.Contains(d.Id))
            .Select(d => new { d.Id, d.DocumentType, d.NumberText, d.DocumentDate }).ToDictionaryAsync(d => d.Id, cancellationToken);
        var theirs = await db.References.AsNoTracking().Where(r => correctedIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken);
        return references.ToDictionary(
            r => r.Id,
            r => new FiscalDocumentDetails(
                External(r),
                r.CorrectedDocumentId is { } id && corrected.TryGetValue(id, out var d)
                    ? new FiscalReference(d.Id, d.DocumentType, d.NumberText, d.DocumentDate) { External = External(theirs.GetValueOrDefault(id)) }
                    : null));
    }

    private static FiscalExternalNumber? External(SupplierReference? reference) =>
        reference is { SupplierNumber: not null } or { ControlNumber: not null }
            ? new FiscalExternalNumber(reference.SupplierNumber, reference.ControlNumber, reference.SupplierDate)
            : null;
}

/// <summary>Comprobantes vigentes entregados a los proveedores, para los reportes legales.</summary>
internal sealed class IssuedCertificateSource(PurchasingDbContext db) : IFiscalCertificateSource
{
    public Task<IReadOnlyList<FiscalCertificate>> ListAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyList<FiscalCertificate>>(
            async ct =>
            {
                var issued = await db.Documents.AsNoTracking()
                    .Where(d => d.CompanyId == companyId && d.DocumentType == PurchasingDocumentTypes.WithholdingCertificate && d.IssuedAt != null &&
                                d.VoidedAt == null && d.DocumentDate >= from && d.DocumentDate <= to)
                    .Join(db.Certificates.AsNoTracking(), d => d.Id, c => c.Id, (d, c) => new { d.Id, d.NumberText, d.DocumentDate, d.PartyId, c.TaxCode })
                    .OrderBy(c => c.DocumentDate).ThenBy(c => c.Id).ToListAsync(ct);
                var ids = issued.ConvertAll(c => c.Id);
                var stored = await db.CertificateLines.AsNoTracking().Where(l => ids.Contains(l.DocumentId)).ToListAsync(ct);
                var details = await PurchasingFiscalDetails.ReadAsync(db, [.. stored.Select(l => l.SourceDocumentId).Distinct()], ct);
                var lines = stored.OrderBy(l => l.LineNumber).ToLookup(l => l.DocumentId, l => new FiscalCertificateLine(
                    l.SourceDocumentId, l.SourceType, l.SourceNumber, l.ControlNumber, l.SourceDate, l.SourceNet, l.TaxBase, l.Rate, l.Withheld,
                    [.. l.Taxes.Select(t => new FiscalTax(t.Code, t.Rate, t.Base, t.Amount, false))],
                    details.GetValueOrDefault(l.SourceDocumentId)?.Corrected));
                return issued.ConvertAll(c => new FiscalCertificate(
                    c.Id, FiscalCertificateSide.Issued, c.TaxCode, c.NumberText, c.DocumentDate!.Value, c.PartyId!.Value, [.. lines[c.Id]]));
            },
            cancellationToken);
}
