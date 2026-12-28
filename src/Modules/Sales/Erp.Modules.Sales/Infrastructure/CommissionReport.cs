using System.Runtime.CompilerServices;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Sales.Contracts;

namespace Erp.Modules.Sales.Infrastructure;

internal sealed class CommissionReport(IReportConnectionFactory reports, ITenantContext tenant) : ICommissionReport
{
    private static readonly Keyset<CommissionSalespersonRow> ByNet = Keyset.For<CommissionSalespersonRow>()
        .Descending(r => r.Net, "net").Unique(r => r.SalespersonId, "salesperson_id");

    private static readonly Keyset<CommissionMovement> Newest = Keyset.For<CommissionMovement>()
        .Descending(m => m.Day, "day").Unique(m => m.Id, "id", descending: true);

    private const string Where =
        """
        e.tenant_id = @Tenant AND e.company_id = @CompanyId AND e.date BETWEEN @From AND @To
          AND (@Branches::uuid[] IS NULL OR e.branch_id = ANY(@Branches::uuid[]))
          AND (@SalespersonId::uuid IS NULL OR e.salesperson_id = @SalespersonId::uuid)
        """;

    private const string Salespeople =
        $"""
        SELECT salesperson_id, sales, earned, earned - net AS subtracted, net
          FROM (SELECT e.salesperson_id, sum(e.base_amount) AS sales, sum(e.amount) AS net,
                       coalesce(sum(e.amount) FILTER (WHERE e.amount > 0 AND NOT e.is_reversal), 0) AS earned
                  FROM sales.commission_entry AS e WHERE {Where} GROUP BY e.salesperson_id) AS s
        """;

    private const string Movements =
        $"""
        SELECT e.id, to_char(e.date, 'YYYY-MM-DD') AS day, e.salesperson_id, e.document_id, d.document_type, d.number_text, d.party_id,
               e.is_reversal, e.base_amount, e.percent, e.amount
          FROM sales.commission_entry AS e
          JOIN sales.document AS d ON d.tenant_id = @Tenant AND d.id = e.document_id
         WHERE {Where}
        """;

    public async Task<CommissionPage<CommissionSalespersonRow, CommissionTotals>> ListAsync(
        CommissionReportFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken);
        var rows = await connection.PageAsync(SalespeopleQuery(filter), page, cancellationToken);
        var totals = page.Cursor is not null
            ? null
            : await connection.SingleAsync<CommissionTotals>(
                $"""
                SELECT count(*)::int AS Salespeople, coalesce(sum(sales), 0) AS Sales, coalesce(sum(earned), 0) AS Earned,
                       coalesce(sum(subtracted), 0) AS Subtracted, coalesce(sum(net), 0) AS Net
                  FROM ({Salespeople}) AS r
                """,
                Parameters(filter), cancellationToken);
        return new CommissionPage<CommissionSalespersonRow, CommissionTotals>(rows, totals);
    }

    public IAsyncEnumerable<CommissionSalespersonRow> StreamAsync(CommissionReportFilter filter, CancellationToken cancellationToken) =>
        StreamAsync(SalespeopleQuery(filter), cancellationToken);

    public async Task<CommissionPage<CommissionMovement, CommissionMovementTotals>> ListMovementsAsync(
        CommissionReportFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken);
        var rows = await connection.PageAsync(MovementsQuery(filter), page, cancellationToken);
        var totals = page.Cursor is not null
            ? null
            : await connection.SingleAsync<CommissionMovementTotals>(
                $"""
                SELECT count(*) AS Movements, coalesce(sum(e.base_amount), 0) AS Sales, coalesce(sum(e.amount), 0) AS Amount
                  FROM sales.commission_entry AS e WHERE {Where}
                """,
                Parameters(filter), cancellationToken);
        return new CommissionPage<CommissionMovement, CommissionMovementTotals>(rows, totals);
    }

    public IAsyncEnumerable<CommissionMovement> StreamMovementsAsync(CommissionReportFilter filter, CancellationToken cancellationToken) =>
        StreamAsync(MovementsQuery(filter), cancellationToken);

    private async IAsyncEnumerable<T> StreamAsync<T>(ReportQuery<T> query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken, export: true);
        await foreach (var row in connection.StreamAsync(query, cancellationToken))
        {
            yield return row;
        }
    }

    private ReportQuery<CommissionSalespersonRow> SalespeopleQuery(CommissionReportFilter filter) => new(
        ByNet,
        k => $"""
            SELECT salesperson_id AS SalespersonId, sales AS Sales, earned AS Earned, subtracted AS Subtracted, net AS Net
              FROM ({Salespeople}) AS r WHERE {k.Where} ORDER BY {k.OrderBy} LIMIT {k.Limit}
            """,
        Parameters(filter));

    private ReportQuery<CommissionMovement> MovementsQuery(CommissionReportFilter filter) => new(
        Newest,
        k => $"""
            SELECT id AS Id, day AS Day, salesperson_id AS SalespersonId, document_id AS DocumentId, document_type AS DocumentType,
                   number_text AS Number, party_id AS CustomerId, is_reversal AS IsReversal, base_amount AS Sales, percent AS Percent, amount AS Amount
              FROM ({Movements}) AS r WHERE {k.Where} ORDER BY {k.OrderBy} LIMIT {k.Limit}
            """,
        Parameters(filter));

    private object Parameters(CommissionReportFilter filter) => new
    {
        Tenant = tenant.TenantId!.Value, filter.CompanyId, filter.From, filter.To, filter.SalespersonId, Branches = filter.Branches?.ToArray(),
    };
}
