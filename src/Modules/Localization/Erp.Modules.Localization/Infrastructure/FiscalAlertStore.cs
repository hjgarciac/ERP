using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Localization.Infrastructure;

internal sealed class FiscalAlertStore(LocalizationDbContext db, TimeProvider clock) : IFiscalAlertStore
{
    /// <summary>Lo calcula PostgreSQL: en modo de globalización invariante, Windows no conoce las zonas IANA.</summary>
    public Task<DateOnly> GetTodayAsync(string timeZone, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return db.ExecuteInTenantTransactionAsync(
            ct => db.Database.SqlQuery<DateOnly>($"""SELECT ({now} AT TIME ZONE {timeZone})::date AS "Value" """).SingleAsync(ct), cancellationToken);
    }

    public Task<bool> TryAddAsync(FiscalDeadlineAlert alert, Action publish, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                await db.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended('fiscal-alert:' || current_setting('app.tenant_id'), 0))", ct);
                if (await db.FiscalDeadlineAlerts.AnyAsync(
                        a => a.CompanyId == alert.CompanyId && a.Obligation == alert.Obligation && a.PeriodStart == alert.PeriodStart &&
                            a.DueDate == alert.DueDate && a.DaysBefore == alert.DaysBefore,
                        ct))
                {
                    return false;
                }

                db.FiscalDeadlineAlerts.Add(alert);
                publish();
                await db.SaveChangesAsync(ct);
                return true;
            },
            cancellationToken);
}
