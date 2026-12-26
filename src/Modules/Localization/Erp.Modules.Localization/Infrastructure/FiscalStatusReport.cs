using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Localization.Contracts;

namespace Erp.Modules.Localization.Infrastructure;

internal sealed class FiscalStatusReport(IReportConnectionFactory reports, ITenantContext tenant) : IFiscalStatusReport
{
    public async Task<FiscalStatusResult> CountAsync(FiscalStatusFilter filter, CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken);
        var counts = await connection.ListAsync<FiscalStatusCount>(
            """
            SELECT s.document_type AS DocumentType, s.status AS Status, count(*) AS Documents,
                   count(*) FILTER (WHERE s.in_contingency AND s.settled_at IS NULL) AS InContingency
              FROM localization.fiscal_submission AS s
             WHERE s.tenant_id = @Tenant AND s.company_id = @CompanyId
               AND s.issued_at >= (@From::timestamp AT TIME ZONE @TimeZone) AND s.issued_at < ((@To + 1)::timestamp AT TIME ZONE @TimeZone)
               AND (@Branches::uuid[] IS NULL OR s.branch_id = ANY(@Branches::uuid[]))
               AND NOT EXISTS (SELECT 1 FROM localization.fiscal_submission AS later
                                WHERE later.tenant_id = s.tenant_id AND later.document_id = s.document_id AND later.round > s.round)
             GROUP BY s.document_type, s.status
             ORDER BY s.document_type, s.status
            """,
            new
            {
                Tenant = tenant.TenantId!.Value, filter.CompanyId, Branches = filter.Branches?.ToArray(), filter.From, filter.To, filter.TimeZone,
            },
            cancellationToken);
        return new FiscalStatusResult(counts, connection.DataAsOf);
    }
}
