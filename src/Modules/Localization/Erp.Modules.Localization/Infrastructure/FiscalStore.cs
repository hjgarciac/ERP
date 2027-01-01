using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Localization.Infrastructure;

internal sealed class FiscalStore(LocalizationDbContext db) : IFiscalStore
{
    public Task<T> ExecuteForCompanyAsync<T>(Guid companyId, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        ExecuteLockedAsync(FiscalLocks.Company(companyId), work, cancellationToken);

    public Task<T> ExecuteForDocumentAsync<T>(Guid documentId, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        ExecuteLockedAsync(FiscalLocks.Document(documentId), work, cancellationToken);

    public Task<List<CompanyFiscalConnection>> ListConnectionsAsync(Guid companyId, CancellationToken cancellationToken) =>
        ReadAsync(ct => db.FiscalConnections.Where(c => c.CompanyId == companyId).OrderByDescending(c => c.Id).ToListAsync(ct), cancellationToken);

    public Task<CompanyFiscalConnection?> FindConnectionAsync(Guid id, CancellationToken cancellationToken) =>
        ReadAsync(ct => db.FiscalConnections.FirstOrDefaultAsync(c => c.Id == id, ct), cancellationToken);

    public Task<CompanyFiscalConnection?> FindActiveConnectionAsync(Guid companyId, CancellationToken cancellationToken) =>
        ReadAsync(
            ct => db.FiscalConnections.FirstOrDefaultAsync(c => c.CompanyId == companyId && c.Status == FiscalConnectionStates.Active, ct),
            cancellationToken);

    public void Add(CompanyFiscalConnection connection) => db.FiscalConnections.Add(connection);

    public void ExpectVersion(CompanyFiscalConnection connection, uint version) => db.ExpectVersion(connection, version);

    public Task<FiscalSubmission?> FindLatestAsync(Guid documentId, CancellationToken cancellationToken) =>
        ReadAsync(
            ct => db.FiscalSubmissions.Where(s => s.DocumentId == documentId).OrderByDescending(s => s.Round).FirstOrDefaultAsync(ct),
            cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> FindControlNumbersAsync(
        IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken) => documentIds.Count == 0
        ? new Dictionary<Guid, string>()
        : await ReadAsync(
            ct => db.FiscalSubmissions
                .Where(s => documentIds.Contains(s.DocumentId) && s.Status == FiscalSubmissionStates.Accepted && s.ControlNumber != null)
                .ToDictionaryAsync(s => s.DocumentId, s => s.ControlNumber!, ct),
            cancellationToken);

    public void Add(FiscalSubmission submission) => db.FiscalSubmissions.Add(submission);

    /// <summary>Con envíos sin terminar, les toque ya o no: los que esperan también se miden.</summary>
    internal const string QueuedSubmissionsSql =
        "SELECT 1 FROM localization.fiscal_submission WHERE tenant_id = $1 AND next_attempt_at IS NOT NULL";

    internal const string DueDeliveriesSql = "SELECT 1 FROM localization.fiscal_delivery WHERE tenant_id = $1 AND next_attempt_at <= $2";

    public Task<List<FiscalQueueStatus>> MeasureQueueAsync(CancellationToken cancellationToken) =>
        ReadAsync(
            ct => db.FiscalSubmissions
                .Where(s => s.NextAttemptAt != null &&
                    (s.Status == FiscalSubmissionStates.Queued || s.Status == FiscalSubmissionStates.Sending ||
                     s.Status == FiscalSubmissionStates.Uncertain || s.Status == FiscalSubmissionStates.Pending))
                .GroupBy(s => s.Status)
                .Select(g => new FiscalQueueStatus(g.Key, g.Count(), g.Min(s => EF.Property<DateTimeOffset>(s, AuditColumns.CreatedAt))))
                .ToListAsync(ct),
            cancellationToken);

    public Task<List<Guid>> ListDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        ReadAsync(
            ct => db.FiscalSubmissions.Where(s => s.NextAttemptAt <= now)
                .OrderBy(s => s.NextAttemptAt).ThenBy(s => s.Id).Select(s => s.Id).Take(limit).ToListAsync(ct),
            cancellationToken);

    public Task<FiscalSubmission?> ClaimAsync(Guid id, DateTimeOffset now, DateTimeOffset until, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                // Quien llega segundo espera a la fila y vuelve a comprobar la condición: ya no la cumple.
                var claimed = await db.FiscalSubmissions.Where(s => s.Id == id && s.NextAttemptAt <= now)
                    .ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAttemptAt, until), ct);
                return claimed == 0 ? null : await db.FiscalSubmissions.FirstAsync(s => s.Id == id, ct);
            },
            cancellationToken);

    public Task<FiscalSubmission?> FindSubmissionAsync(Guid id, CancellationToken cancellationToken) =>
        ReadAsync(ct => db.FiscalSubmissions.FirstOrDefaultAsync(s => s.Id == id, ct), cancellationToken);

    public void Add(FiscalDelivery delivery) => db.FiscalDeliveries.Add(delivery);

    public Task<FiscalDelivery?> FindDeliveryAsync(Guid id, CancellationToken cancellationToken) =>
        ReadAsync(ct => db.FiscalDeliveries.FirstOrDefaultAsync(d => d.Id == id, ct), cancellationToken);

    public Task<FiscalDelivery?> FindLatestDeliveryAsync(Guid documentId, CancellationToken cancellationToken) =>
        ReadAsync(
            ct => db.FiscalDeliveries.Where(d => d.DocumentId == documentId).OrderByDescending(d => d.Id).FirstOrDefaultAsync(ct),
            cancellationToken);

    public Task<List<Guid>> ListDueDeliveriesAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        ReadAsync(
            ct => db.FiscalDeliveries.Where(d => d.NextAttemptAt <= now)
                .OrderBy(d => d.NextAttemptAt).ThenBy(d => d.Id).Select(d => d.Id).Take(limit).ToListAsync(ct),
            cancellationToken);

    public Task<FiscalDelivery?> ClaimDeliveryAsync(Guid id, DateTimeOffset now, DateTimeOffset until, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var claimed = await db.FiscalDeliveries.Where(d => d.Id == id && d.NextAttemptAt <= now)
                    .ExecuteUpdateAsync(set => set.SetProperty(d => d.NextAttemptAt, until).SetProperty(d => d.ErrorCode, (string?)null), ct);
                return claimed == 0 ? null : await db.FiscalDeliveries.FirstAsync(d => d.Id == id, ct);
            },
            cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    private Task<T> ReadAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(work, cancellationToken);

    private Task<T> ExecuteLockedAsync<T>(string key, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                await db.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended('localization:' || current_setting('app.tenant_id') || {key}, 0))", ct);
                var result = await work(ct);
                await db.SaveChangesAsync(ct);
                return result;
            },
            cancellationToken);
}

/// <summary>Llaves de los candados, después del tenant. La anulación de un documento toma el mismo que su transmisión.</summary>
internal static class FiscalLocks
{
    public static string Company(Guid companyId) => $":fiscal-company:{companyId}";

    public static string Document(Guid documentId) => $":fiscal-document:{documentId}";
}
