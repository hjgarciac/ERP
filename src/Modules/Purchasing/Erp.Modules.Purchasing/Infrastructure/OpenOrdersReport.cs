using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.States;
using Erp.Documents.Model;
using Erp.Modules.Purchasing.Contracts;

namespace Erp.Modules.Purchasing.Infrastructure;

internal sealed class OpenOrdersReport(IReportConnectionFactory reports, ITenantContext tenant) : IOpenOrdersReport
{
    public async Task<IReadOnlyList<PendingOrder>> ListPendingAsync(
        Guid companyId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        if (productIds.Count == 0)
        {
            return [];
        }

        await using var connection = await reports.OpenAsync(cancellationToken);
        return await connection.ListAsync<PendingOrder>(
            """
            SELECT p.product_id AS ProductId, p.warehouse_id AS WarehouseId, sum(p.pending) AS Quantity
              FROM (SELECT coalesce(l.variant_id, l.product_id) AS product_id, l.warehouse_id,
                           l.quantity_base - coalesce((
                             SELECT sum(k.quantity_base)
                               FROM purchasing.document_link AS k
                               JOIN purchasing.document AS r ON r.tenant_id = k.tenant_id AND r.id = k.document_id
                              WHERE k.tenant_id = l.tenant_id AND k.source_line_id = l.id AND k.kind = @Fulfill
                                AND r.issued_at IS NOT NULL AND r.voided_at IS NULL), 0) AS pending
                      FROM purchasing.document_line AS l
                      JOIN purchasing.document AS o ON o.tenant_id = l.tenant_id AND o.id = l.document_id
                     WHERE l.tenant_id = @Tenant AND l.warehouse_id IS NOT NULL
                       AND (l.product_id = ANY(@Products) OR l.variant_id = ANY(@Products))
                       AND o.document_type = @Order AND o.company_id = @Company AND o.status = @Issued AND o.voided_at IS NULL) AS p
             WHERE p.pending > 0 AND p.product_id = ANY(@Products)
             GROUP BY 1, 2
            """,
            new
            {
                Tenant = tenant.TenantId!.Value, Company = companyId, Products = productIds.ToArray(), Order = PurchasingDocumentTypes.Order,
                DocumentStates.Issued, DocumentLinkKinds.Fulfill,
            },
            cancellationToken);
    }
}
