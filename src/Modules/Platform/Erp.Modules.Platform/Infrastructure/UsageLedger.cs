using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Application.Usage;
using Erp.Modules.Platform.Contracts.Usage;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>Sumas atómicas en SQL: varios workers cuentan a la vez sin perder ni esperar reintentos.</summary>
internal sealed class UsageLedger(PlatformTenantDbContext db, ITenantContext tenant, TimeProvider clock) : IUsageLedger
{
    private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    public Task<long> AddAsync(string metric, DateOnly period, long amount, CancellationToken cancellationToken)
    {
        var (tenantId, now, user) = (TenantId, clock.GetUtcNow(), SystemUser.Id);

        // Lo acumulado parte del último nivel conocido la primera vez que se mueve en un mes.
        var carries = metric == UsageMetrics.Storage;
        return db.ExecuteInTenantTransactionAsync(
            async ct => (await db.Database.SqlQuery<long>(
                $"""
                 INSERT INTO platform.usage_counter AS c (tenant_id, period, metric, value, created_at, created_by)
                 VALUES ({tenantId}, {period}, {metric},
                         greatest(0, {amount} + coalesce((
                             SELECT p.value FROM platform.usage_counter p
                              WHERE {carries} AND p.tenant_id = {tenantId} AND p.metric = {metric} AND p.period < {period}
                              ORDER BY p.period DESC LIMIT 1), 0)),
                         {now}, {user})
                 ON CONFLICT (tenant_id, period, metric) DO UPDATE
                    SET value = greatest(0, c.value + {amount}), updated_at = {now}, updated_by = {user}
                 RETURNING value AS "Value"
                 """).ToListAsync(ct)).Single(),
            cancellationToken);
    }

    public Task<long?> AddActiveUserAsync(DateOnly period, Guid userId, CancellationToken cancellationToken)
    {
        var (tenantId, now, user) = (TenantId, clock.GetUtcNow(), SystemUser.Id);
        return db.ExecuteInTenantTransactionAsync<long?>(
            async ct => await db.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO platform.usage_active_user (tenant_id, period, user_id, created_at, created_by)
                 VALUES ({tenantId}, {period}, {userId}, {now}, {user})
                 ON CONFLICT DO NOTHING
                 """, ct) == 1
                ? await AddAsync(UsageMetrics.ActiveUsers, period, 1, ct)
                : null,
            cancellationToken);
    }

    public Task<bool> RaiseAlertAsync(string metric, DateOnly period, long value, long included, CancellationToken cancellationToken)
    {
        var (tenantId, now, user) = (TenantId, clock.GetUtcNow(), SystemUser.Id);
        return db.ExecuteInTenantTransactionAsync(
            async ct => await db.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO platform.usage_alert (tenant_id, period, metric, value, included, raised_at, created_at, created_by)
                 VALUES ({tenantId}, {period}, {metric}, {value}, {included}, {now}, {now}, {user})
                 ON CONFLICT DO NOTHING
                 """, ct) == 1,
            cancellationToken);
    }

    public Task<IReadOnlyList<UsageRow>> ListAsync(DateOnly from, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<UsageRow>>(
            async ct =>
            {
                var counters = await db.UsageCounters.AsNoTracking().Where(c => c.Period >= from).ToListAsync(ct);
                counters.AddRange(await db.UsageCounters.AsNoTracking()
                    .Where(c => c.Period < from && c.Metric == UsageMetrics.Storage)
                    .OrderByDescending(c => c.Period).Take(1).ToListAsync(ct));
                var alerts = await db.UsageAlerts.AsNoTracking().Where(a => a.Period >= from)
                    .ToDictionaryAsync(a => (a.Period, a.Metric), a => (DateTimeOffset?)a.RaisedAt, ct);
                return [.. counters.Select(c => new UsageRow(c.Period, c.Metric, c.Value, alerts.GetValueOrDefault((c.Period, c.Metric))))];
            },
            cancellationToken);
}
