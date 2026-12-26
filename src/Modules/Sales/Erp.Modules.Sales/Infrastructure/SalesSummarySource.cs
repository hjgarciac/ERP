using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Sales.Contracts;

namespace Erp.Modules.Sales.Infrastructure;

internal sealed class SalesSummarySource(ITenantConnectionFactory connections, ITenantContext tenant) : ISalesSummarySource
{
    private static readonly string[] Bills = [SalesDocumentTypes.Invoice, SalesDocumentTypes.PosTicket];
    private static readonly string[] Types = [.. Bills, SalesDocumentTypes.CreditNote, SalesDocumentTypes.DebitNote];

    /// <summary>Documentos que cuentan ese día, con su signo.</summary>
    private const string Documents =
        $"""
        SELECT d.id, d.party_id, d.document_type, d.exchange_rate, d.net_total, d.tax_total, d.base_total,
               CASE WHEN d.document_type = '{SalesDocumentTypes.CreditNote}' THEN -1 ELSE 1 END AS sign
          FROM sales.document AS d
         WHERE d.tenant_id = @Tenant AND d.document_type = ANY(@Types) AND d.company_id = @CompanyId AND d.document_date = @Day
           AND d.branch_id = @BranchId AND d.issued_at IS NOT NULL AND d.voided_at IS NULL
        """;

    public async Task<IReadOnlyList<SalesDay>> ListDaysAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        await using var reader = await transaction.Connection.ExecuteReaderAsync(new CommandDefinition(
            """
            SELECT DISTINCT company_id, branch_id, document_date FROM sales.document
             WHERE tenant_id = @Tenant AND document_type = ANY(@Types) AND issued_at IS NOT NULL
            """,
            new { Tenant = tenant.TenantId!.Value, Types }, transaction.Transaction, cancellationToken: cancellationToken));
        var days = new List<SalesDay>();
        while (await reader.ReadAsync(cancellationToken))
        {
            days.Add(new SalesDay(reader.GetGuid(0), reader.GetGuid(1), reader.GetFieldValue<DateOnly>(2)));
        }

        return days;
    }

    public async Task<SalesDayTotals> ReadDayAsync(SalesDay day, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var parameters = new { Tenant = tenant.TenantId!.Value, Types, Bills, day.CompanyId, day.BranchId, day.Day };

        // Una nota débito cobra un ajuste y una crédito sin mercancía (disposición 4) corrige el valor: ninguna cambia lo vendido.
        var products = await transaction.Connection.QueryAsync<ProductSales>(new CommandDefinition(
            $"""
            SELECT coalesce(l.variant_id, l.product_id) AS ProductId,
                   sum(CASE WHEN d.document_type = '{SalesDocumentTypes.DebitNote}' OR r.disposition = {(int)Domain.ReturnDisposition.NoGoods}
                              OR l.product_id IS NULL THEN 0 ELSE d.sign * l.quantity_base END) AS Quantity,
                   sum(d.sign * round(l.discount_total * d.exchange_rate, 4)) AS Discount,
                   sum(d.sign * round(l.net_amount * d.exchange_rate, 4)) AS Net,
                   sum(d.sign * round(l.tax_amount * d.exchange_rate, 4)) AS Tax,
                   sum(d.sign * round(l.total * d.exchange_rate, 4)) AS Total
              FROM ({Documents}) AS d
              JOIN sales.document_line AS l ON l.tenant_id = @Tenant AND l.document_id = d.id
              LEFT JOIN sales.return_line AS r ON r.tenant_id = l.tenant_id AND r.line_id = l.id
             GROUP BY 1
            """,
            parameters, transaction.Transaction, cancellationToken: cancellationToken));
        var parties = await transaction.Connection.QueryAsync<PartySales>(new CommandDefinition(
            $"""
            SELECT t.salesperson_id AS SalespersonId, d.party_id AS PartyId,
                   (count(*) FILTER (WHERE d.document_type = ANY(@Bills)))::int AS Documents,
                   sum(d.sign * round(d.net_total * d.exchange_rate, 4)) AS Net,
                   sum(d.sign * round(d.tax_total * d.exchange_rate, 4)) AS Tax, sum(d.sign * d.base_total) AS Total
              FROM ({Documents}) AS d
              LEFT JOIN sales.sales_terms AS t ON t.tenant_id = @Tenant AND t.document_id = d.id
             GROUP BY 1, 2
            """,
            parameters, transaction.Transaction, cancellationToken: cancellationToken));
        return new SalesDayTotals(products.AsList(), parties.AsList());
    }
}
