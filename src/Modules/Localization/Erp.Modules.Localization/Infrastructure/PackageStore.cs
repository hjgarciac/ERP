using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Localization.Infrastructure;

internal sealed class PackageStore(LocalizationDbContext db) : IPackageStore
{
    public Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                await db.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended('localization:' || current_setting('app.tenant_id'), 0))", ct);
                var result = await work(ct);
                await db.SaveChangesAsync(ct);
                return result;
            },
            cancellationToken);

    public Task<List<CompanyPackageSeed>> ListSeedsAsync(string package, CancellationToken cancellationToken) =>
        db.Seeds.Where(s => s.Package == package).ToListAsync(cancellationToken);

    public Task<List<SeededRuleSet>> ListRuleSetsAsync(string package, CancellationToken cancellationToken) =>
        db.RuleSets.Where(s => s.Package == package).ToListAsync(cancellationToken);

    public Task<List<CompanyPackageItem>> ListItemsAsync(Guid companyId, string package, CancellationToken cancellationToken) =>
        db.Items.Where(i => i.CompanyId == companyId && i.Package == package).ToListAsync(cancellationToken);

    public void Add(CompanyPackageSeed seed) => db.Seeds.Add(seed);

    public void Add(SeededRuleSet ruleSet) => db.RuleSets.Add(ruleSet);

    public void Add(CompanyPackageItem item) => db.Items.Add(item);

    public void Remove(IEnumerable<CompanyPackageItem> items) => db.Items.RemoveRange(items);
}
