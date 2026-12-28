using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Sales.Application;
using Erp.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Infrastructure;

internal sealed class CommissionStore(SalesDbContext db) : ICommissionRateStore, ICommissionLedger
{
    public Task<CommissionRate?> FindAsync(Guid companyId, Guid rateId, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.CommissionRates.FirstOrDefaultAsync(r => r.Id == rateId && r.CompanyId == companyId, ct), cancellationToken);

    public Task<IReadOnlyList<CommissionRate>> ListAsync(Guid companyId, Guid? salespersonId, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyList<CommissionRate>>(
            async ct => await db.CommissionRates.Where(r => r.CompanyId == companyId && r.SalespersonId == salespersonId).ToListAsync(ct),
            cancellationToken);

    // Primero el propio, aunque sea 0: reemplaza al general.
    public Task<decimal?> FindPercentAsync(Guid companyId, Guid salespersonId, DateOnly date, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(
            ct => db.CommissionRates
                .Where(r => r.CompanyId == companyId && (r.SalespersonId == salespersonId || r.SalespersonId == null) && !r.IsVoided &&
                            r.ValidFrom <= date && (r.ValidTo == null || r.ValidTo >= date))
                .OrderBy(r => r.SalespersonId == null)
                .Select(r => (decimal?)r.Percent)
                .FirstOrDefaultAsync(ct),
            cancellationToken);

    public Task<CommissionEntry?> FindIssuedAsync(Guid documentId, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(
            ct => db.CommissionEntries.AsNoTracking().FirstOrDefaultAsync(e => e.DocumentId == documentId && !e.IsReversal, ct), cancellationToken);

    public void Add(CommissionEntry entry) => db.Add(entry);

    public void Add(CommissionRate rate) => db.Add(rate);

    public void ExpectVersion(CommissionRate rate, uint version) => db.ExpectVersion(rate, version);

    public uint VersionOf(CommissionRate rate) => db.GetVersion(rate);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public Task<T> ExecuteExclusivelyAsync<T>(
        Guid companyId, Guid? salespersonId, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var resource = $"{companyId}:{salespersonId}";
                await db.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended('sales.commission:' || current_setting('app.tenant_id') || ':' || {resource}, 0))",
                    ct);
                return await work(ct);
            },
            cancellationToken);
}

/// <summary>Filtro de los porcentajes de una empresa.</summary>
/// <param name="SalespersonId">Solo los suyos, sin el general.</param>
/// <param name="EndsFrom">Solo los que rigen ese día o después; <c>null</c> = todo el historial, también los anulados.</param>
internal sealed record CommissionRateFilter(Guid CompanyId, Guid? SalespersonId, DateOnly? EndsFrom);

internal sealed class CommissionQueries(SalesDbContext db)
{
    private static readonly Keyset<CommissionRate> Newest = Keyset.For<CommissionRate>().Unique(r => r.Id, descending: true);

    public async Task<CursorPage<(CommissionRate Rate, uint Version)>> ListRatesAsync(
        CommissionRateFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        // Con seguimiento: la versión (xmin) es una propiedad sombra.
        var query = db.CommissionRates.Where(r => r.CompanyId == filter.CompanyId);
        query = filter.SalespersonId is null ? query : query.Where(r => r.SalespersonId == filter.SalespersonId);
        query = filter.EndsFrom is null ? query : query.Where(r => !r.IsVoided && (r.ValidTo == null || r.ValidTo >= filter.EndsFrom));
        var found = await db.ReadInTenantAsync(ct => query.ToCursorPageAsync(Newest, page, ct), cancellationToken);
        return found.Map(r => (r, db.GetVersion(r)));
    }
}
