using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Platform.Application.Flags;
using Erp.Modules.Platform.Application.Subscriptions;
using Erp.Modules.Platform.Domain.Flags;
using Erp.Modules.Platform.Domain.Plans;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.Modules.Platform.Domain.Tenants;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class TenantContracts(CatalogDbContextFactory<PlatformDbContext> contexts) : ITenantContracts
{
    public async Task<T> ExecuteAsync<T>(
        Guid tenantId, Func<ITenantContractSession, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var db = contexts.CreateFor(tenantId);
        return await db.ExecuteInTenantTransactionAsync(ct => work(new Session(db, tenantId), ct), cancellationToken);
    }

    private sealed class Session(PlatformDbContext db, Guid tenantId) : ITenantContractSession
    {
        public Task<Tenant?> FindTenantAsync(CancellationToken cancellationToken) =>
            db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        public async Task<TenantContract> GetContractAsync(CancellationToken cancellationToken) => new(
            await db.Set<Subscription>().OrderByDescending(s => s.ValidFrom).ToListAsync(cancellationToken),
            await db.Set<TenantAddOn>().OrderByDescending(a => a.ValidFrom).ToListAsync(cancellationToken),
            await db.Set<EntitlementGrant>().OrderByDescending(e => e.ValidFrom).ToListAsync(cancellationToken));

        public async Task<IReadOnlyList<TenantFeatureFlag>> ListFlagsAsync(CancellationToken cancellationToken) =>
            await db.Set<TenantFeatureFlag>().ToListAsync(cancellationToken);

        public void Add(Entitled item) => db.Add(item);

        public void Add(TenantFeatureFlag flag) => db.Add(flag);

        public void Remove(TenantFeatureFlag flag) => db.Remove(flag);

        public Task SaveChangesAsync(CancellationToken cancellationToken) => PlatformSave.SaveAsync(db, cancellationToken);
    }
}

internal static class PlatformSave
{
    /// <summary>Guarda; si otro operador se adelantó, conflicto de concurrencia.</summary>
    public static async Task SaveAsync(DbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new DomainException(CommonErrors.ConcurrencyConflict);
        }
    }
}

internal sealed class PlanCatalogReader(PlatformDbContext db) : IPlanCatalogReader
{
    public Task<PlanCatalog> GetAsync(CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct => new PlanCatalog(
                await db.Set<ProductModule>().AsNoTracking().OrderBy(m => m.SortOrder).ToListAsync(ct),
                await db.Set<ProductFeature>().AsNoTracking().OrderBy(f => f.Code).ToListAsync(ct),
                await db.Set<Plan>().AsNoTracking().AsSplitQuery()
                    .Include(p => p.Modules).Include(p => p.Features).OrderBy(p => p.SortOrder).ToListAsync(ct),
                await db.Set<AddOn>().AsNoTracking().OrderBy(a => a.SortOrder).ToListAsync(ct)),
            cancellationToken);
}

internal sealed class FlagRolloutRepository(PlatformDbContext db) : IFlagRolloutRepository
{
    public Task<IReadOnlyList<FlagRollout>> ListAsync(CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<FlagRollout>>(
            async ct => await db.Set<FlagRollout>().ToListAsync(ct), cancellationToken);

    public void Add(FlagRollout rollout) => db.Add(rollout);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => PlatformSave.SaveAsync(db, cancellationToken);
}

/// <summary>Lista de tenants de la consola de plataforma.</summary>
internal sealed class TenantQueries(PlatformDbContext db) : ITenantQueries
{
    private static readonly Keyset<Tenant> ByName = Keyset.For<Tenant>().Ascending(t => t.Name).Unique(t => t.Id);

    public Task<CursorPage<TenantListItem>> ListAsync(string? search, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.Tenants.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = "%" + search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(t => EF.Functions.ILike(t.Name, pattern, "\\"));
        }

        return db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var plans = await db.Set<Plan>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct);
                return (await query.ToCursorPageAsync(ByName, page, ct))
                    .Map(t => new TenantListItem(t.Id, t.Name, TenantStatusNames.ToName(t.Status), plans[t.PlanId], t.Region));
            },
            cancellationToken);
    }
}
