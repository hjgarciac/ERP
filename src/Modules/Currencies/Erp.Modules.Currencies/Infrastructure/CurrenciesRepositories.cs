using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Currencies.Application;
using Erp.Modules.Currencies.Domain;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Currencies.Infrastructure;

internal sealed class CurrencySettingsRepository(CurrenciesDbContext db) : ICurrencySettingsRepository
{
    private readonly RecentReads<string, EnabledCurrency> _currencies = new(db);

    public Task<IReadOnlyList<EnabledCurrency>> ListCurrenciesAsync(CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyList<EnabledCurrency>>(
            async ct => await db.Currencies.Where(c => c.CompanyId == null).OrderBy(c => c.Code).ToListAsync(ct), cancellationToken);

    public Task<EnabledCurrency?> FindCurrencyAsync(string code, CancellationToken cancellationToken) =>
        _currencies.GetAsync(
            code,
            token => db.ReadInTenantAsync(
                ct => db.Currencies.AsNoTracking().FirstOrDefaultAsync(c => c.CompanyId == null && c.Code == code, ct), token),
            cancellationToken);

    public void Add(EnabledCurrency currency) => db.Currencies.Add(currency);

    public Task<IReadOnlyList<RateType>> ListRateTypesAsync(CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyList<RateType>>(
            async ct => await db.RateTypes.OrderBy(t => t.Code).ToListAsync(ct), cancellationToken);

    public void Add(RateType type) => db.RateTypes.Add(type);

    public uint GetRowVersion(object entity) => db.GetVersion(entity);

    public void ExpectRowVersion(object entity, uint rowVersion) => db.ExpectVersion(entity, rowVersion);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteExclusivelyAsync("currencies.settings:", work, cancellationToken);
}

internal sealed class ExchangeRateRepository(CurrenciesDbContext db) : IExchangeRateRepository
{
    public Task<ExchangeRate?> FindAsync(Guid rateId, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Rates.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rateId, ct), cancellationToken);

    public Task<bool> IsCurrentAsync(Guid rateId, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.CurrentRates().AnyAsync(r => r.Id == rateId, ct), cancellationToken);

    public Task<ExchangeRate?> FindCurrentAsync(RateSlot slot, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(
            ct => db.CurrentRates().FirstOrDefaultAsync(
                r => r.FromCurrency == slot.From && r.ToCurrency == slot.To && r.RateType == slot.RateType &&
                     r.ValueDate == slot.ValueDate && r.ValueTime == slot.ValueTime,
                ct),
            cancellationToken);

    public Task<ExchangeRate?> FindLatestAsync(
        string from, string to, string rateType, DateOnly date, TimeOnly time, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(
            ct => db.CurrentRates()
                .Where(r => !r.IsVoid && r.RateType == rateType)
                .Where(r => (r.FromCurrency == from && r.ToCurrency == to) || (r.FromCurrency == to && r.ToCurrency == from))
                .Where(r => r.ValueDate <= date && (r.ValueDate < date || r.ValueTime <= time))
                .OrderByDescending(r => r.ValueDate).ThenByDescending(r => r.ValueTime)
                .FirstOrDefaultAsync(ct),
            cancellationToken);

    public Task<IReadOnlyList<ExchangeRate>> ListCurrentAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlyList<ExchangeRate>>(
            async ct => await db.CurrentRates().Where(r => r.ValueDate >= from && r.ValueDate <= to).ToListAsync(ct), cancellationToken);

    public Task<IReadOnlySet<(string From, string To, string RateType)>> ListDirectionsAsync(CancellationToken cancellationToken) =>
        db.ReadInTenantAsync<IReadOnlySet<(string From, string To, string RateType)>>(
            async ct => (await db.CurrentRates().Where(r => !r.IsVoid)
                    .Select(r => new { r.FromCurrency, r.ToCurrency, r.RateType }).Distinct().ToListAsync(ct))
                .Select(r => (r.FromCurrency, r.ToCurrency, r.RateType)).ToHashSet(),
            cancellationToken);

    public void Add(ExchangeRate rate) => db.Rates.Add(rate);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ExchangeRateConfiguration.SlotIndex,
        })
        {
            throw new DomainException(CurrencyErrors.RateExists);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ExchangeRateConfiguration.ReplacesIndex,
        })
        {
            throw new DomainException(CurrencyErrors.NotCurrent);
        }
    }

    public Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteExclusivelyAsync("currencies.exchange_rate:", work, cancellationToken);
}

internal static class CurrenciesDbContextExtensions
{
    /// <summary>Las que ninguna otra reemplaza.</summary>
    public static IQueryable<ExchangeRate> CurrentRates(this CurrenciesDbContext db) =>
        db.Rates.AsNoTracking().Where(r => !db.Rates.Any(other => other.ReplacesId == r.Id));

    public static Task<T> ExecuteExclusivelyAsync<T>(
        this CurrenciesDbContext db, string resource, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                await db.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended({resource} || current_setting('app.tenant_id'), 0))", ct);
                return await work(ct);
            },
            cancellationToken);
}
