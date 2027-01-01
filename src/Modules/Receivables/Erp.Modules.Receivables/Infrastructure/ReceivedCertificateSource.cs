using Erp.BuildingBlocks.Persistence;
using Erp.Localization.Abstractions.Fiscal;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Receivables.Infrastructure;

/// <summary>Comprobantes vigentes que entregaron los clientes, para los reportes legales. Cuentan desde el día en que se registraron.</summary>
internal sealed class ReceivedCertificateSource(ReceivablesDbContext db) : IFiscalCertificateSource
{
    public Task<IReadOnlyList<FiscalCertificate>> ListAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyList<FiscalCertificate>>(
            async ct =>
            {
                var received = await db.Withholdings.AsNoTracking()
                    .Where(w => w.CompanyId == companyId && w.VoidedAt == null && w.PostingDate >= from && w.PostingDate <= to)
                    .OrderBy(w => w.PostingDate).ThenBy(w => w.Id).ToListAsync(ct);
                var ids = received.ConvertAll(w => w.Id);
                var lines = (await db.WithholdingLines.AsNoTracking().Where(l => ids.Contains(l.WithholdingId))
                        .Join(db.Items.AsNoTracking(), l => l.OpenItemId, i => i.Id, (line, item) => new { line, item }).ToListAsync(ct))
                    .OrderBy(l => l.line.LineNumber).ToLookup(l => l.line.WithholdingId, l => new FiscalCertificateLine(
                        l.item.SourceId, l.item.SourceType, l.item.Number, null, l.item.DocumentDate, null, l.line.TaxBase, null, l.line.Amount, [], null));
                return received.ConvertAll(w => new FiscalCertificate(
                    w.Id, FiscalCertificateSide.Received, w.TaxCode, w.Number, w.PostingDate, w.PartyId, [.. lines[w.Id]]));
            },
            cancellationToken);
}
