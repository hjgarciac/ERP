using Erp.BuildingBlocks.Persistence;
using Erp.Localization.Abstractions.Fiscal;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Infrastructure;

/// <summary>Qué factura corrige cada nota de venta, para los reportes legales.</summary>
internal sealed class SalesFiscalDetails(SalesDbContext db) : IFiscalDocumentDetailSource
{
    public Task<IReadOnlyDictionary<Guid, FiscalDocumentDetails>> FindAsync(
        IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyDictionary<Guid, FiscalDocumentDetails>>(
            async ct => await db.Corrections.AsNoTracking().Where(c => documentIds.Contains(c.Id))
                .Join(db.Documents.AsNoTracking(), c => c.InvoiceId, d => d.Id, (c, d) => new { c.Id, Invoice = d.Id, d.DocumentType, d.NumberText, d.DocumentDate })
                .ToDictionaryAsync(
                    c => c.Id, c => new FiscalDocumentDetails(null, new FiscalReference(c.Invoice, c.DocumentType, c.NumberText, c.DocumentDate)), ct),
            cancellationToken);
}
