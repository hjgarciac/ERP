using System.Runtime.CompilerServices;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;

namespace Erp.Modules.Receivables.Infrastructure;

internal sealed class AgingReport(IReportConnectionFactory reports, ITenantContext tenant) : IAgingReport
{
    private static readonly Keyset<AgingPartyRow> ByBalance = Keyset.For<AgingPartyRow>()
        .Descending(r => r.Balance, "balance").Unique(r => r.PartyId, "party_id");

    /// <summary>
    /// Mismas reglas que <see cref="Aging"/>: de cada vencimiento queda lo que el acumulado hasta él pasa de lo abonado. Se lleva a la
    /// moneda de la empresa en proporción al saldo en libros de la partida.
    /// </summary>
    private const string Parties =
        """
        WITH item AS (
          SELECT i.id, i.party_id, i.nature, i.amount, i.applied, i.due_date,
                 (i.base_amount - i.base_applied) / (i.amount - i.applied) AS rate, i.base_amount - i.base_applied AS base_balance
            FROM receivables.open_item AS i
           WHERE i.tenant_id = @Tenant AND i.company_id = @CompanyId AND i.side = @Side AND i.cancelled_at IS NULL AND i.applied < i.amount
             AND i.document_date <= @AsOf AND (@Branches::uuid[] IS NULL OR i.branch_id = ANY(@Branches::uuid[]))
             AND (@PartyId::uuid IS NULL OR i.party_id = @PartyId::uuid)),
        due AS (
          SELECT i.party_id, i.rate, coalesce(d.due_date, i.due_date) AS due_date, coalesce(d.amount, i.amount) AS amount, i.applied,
                 sum(coalesce(d.amount, i.amount)) OVER (PARTITION BY i.id ORDER BY coalesce(d.due_date, i.due_date), d.number) AS up_to
            FROM item AS i
            LEFT JOIN receivables.item_installment AS d ON d.tenant_id = @Tenant AND d.open_item_id = i.id
           WHERE i.nature = 1),
        pending AS (
          SELECT party_id, @AsOf - due_date AS days, least(amount, greatest(up_to - applied, 0)) * rate AS value, 0::numeric AS credit FROM due
          UNION ALL
          SELECT party_id, 0, 0, base_balance FROM item WHERE nature = 2),
        party AS (
          SELECT party_id,
                 coalesce(round(sum(value) FILTER (WHERE days <= 0), 4), 0) AS current,
                 coalesce(round(sum(value) FILTER (WHERE days BETWEEN 1 AND 30), 4), 0) AS days1to30,
                 coalesce(round(sum(value) FILTER (WHERE days BETWEEN 31 AND 60), 4), 0) AS days31to60,
                 coalesce(round(sum(value) FILTER (WHERE days BETWEEN 61 AND 90), 4), 0) AS days61to90,
                 coalesce(round(sum(value) FILTER (WHERE days > 90), 4), 0) AS over90,
                 round(sum(credit), 4) AS credits
            FROM pending GROUP BY party_id),
        aged AS (
          SELECT party_id, current, days1to30, days31to60, days61to90, over90, credits,
                 current + days1to30 + days31to60 + days61to90 + over90 - credits AS balance
            FROM party)
        """;

    private const string TotalSql =
        $"""
        {Parties}
        SELECT count(*)::int AS Parties, coalesce(sum(current), 0) AS Current, coalesce(sum(days1to30), 0) AS Days1To30,
               coalesce(sum(days31to60), 0) AS Days31To60, coalesce(sum(days61to90), 0) AS Days61To90, coalesce(sum(over90), 0) AS Over90,
               coalesce(sum(credits), 0) AS Credits, coalesce(sum(balance), 0) AS Balance
          FROM aged
        """;

    public async Task<AgingReportPage> ListAsync(AgingReportFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken);
        var rows = await connection.PageAsync(Query(filter), page, cancellationToken);
        var totals = page.Cursor is null ? await connection.SingleAsync<AgingTotals>(TotalSql, Parameters(filter), cancellationToken) : null;
        return new AgingReportPage(rows, totals);
    }

    public async IAsyncEnumerable<AgingPartyRow> StreamAsync(
        AgingReportFilter filter, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken, export: true);
        await foreach (var row in connection.StreamAsync(Query(filter), cancellationToken))
        {
            yield return row;
        }
    }

    public async Task<AgingTotals> TotalAsync(AgingReportFilter filter, CancellationToken cancellationToken)
    {
        await using var connection = await reports.OpenAsync(cancellationToken);
        return await connection.SingleAsync<AgingTotals>(TotalSql, Parameters(filter), cancellationToken);
    }

    private ReportQuery<AgingPartyRow> Query(AgingReportFilter filter) => new(
        ByBalance,
        k => $"""
            {Parties}
            SELECT party_id AS PartyId, current AS Current, days1to30 AS Days1To30, days31to60 AS Days31To60, days61to90 AS Days61To90,
                   over90 AS Over90, credits AS Credits, balance AS Balance
              FROM aged WHERE {k.Where} ORDER BY {k.OrderBy} LIMIT {k.Limit}
            """,
        Parameters(filter));

    private object Parameters(AgingReportFilter filter) => new
    {
        Tenant = tenant.TenantId!.Value, filter.CompanyId, Side = (short)filter.Side, filter.PartyId, filter.AsOf,
        Branches = filter.Branches?.ToArray(),
    };
}
