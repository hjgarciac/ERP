using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Currencies.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Currencies.Infrastructure;

/// <param name="IsCurrent">Ninguna otra la reemplaza.</param>
internal sealed record RateRecord(ExchangeRate Rate, DateTimeOffset CreatedAt, Guid CreatedBy, bool IsCurrent);

/// <summary>Filtros de la lista de tasas.</summary>
/// <param name="From">Moneda de origen.</param>
/// <param name="To">Moneda de destino.</param>
/// <param name="RateType">Tipo de tasa.</param>
/// <param name="DateFrom">Primera fecha valor.</param>
/// <param name="DateTo">Última fecha valor, incluida.</param>
public sealed record RateFilter(string? From, string? To, string? RateType, DateOnly? DateFrom, DateOnly? DateTo);

/// <summary>Listas de tasas, con quién y cuándo las registró.</summary>
internal sealed class CurrenciesQueries(CurrenciesDbContext db)
{
    private static readonly Keyset<ExchangeRate> ByDate = Keyset.For<ExchangeRate>()
        .Descending(r => r.ValueDate).Descending(r => r.ValueTime).Unique(r => r.Id, descending: true);

    /// <summary>Las vigentes sin anular, de la más reciente a la más antigua.</summary>
    public Task<CursorPage<RateRecord>> ListAsync(RateFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        // Con seguimiento: las columnas de auditoría solo las conoce el contexto.
        var query = db.Rates.Where(r => !r.IsVoid && !db.Rates.Any(other => other.ReplacesId == r.Id));
        if (!string.IsNullOrEmpty(filter.From))
        {
            query = query.Where(r => r.FromCurrency == filter.From);
        }

        if (!string.IsNullOrEmpty(filter.To))
        {
            query = query.Where(r => r.ToCurrency == filter.To);
        }

        if (!string.IsNullOrEmpty(filter.RateType))
        {
            query = query.Where(r => r.RateType == filter.RateType);
        }

        if (filter.DateFrom is { } dateFrom)
        {
            query = query.Where(r => r.ValueDate >= dateFrom);
        }

        if (filter.DateTo is { } dateTo)
        {
            query = query.Where(r => r.ValueDate <= dateTo);
        }

        return db.ExecuteInTenantTransactionAsync(
            async ct => (await query.ToCursorPageAsync(ByDate, page, ct)).Map(r => Record(r, isCurrent: true)), cancellationToken);
    }

    /// <summary>Todas las que ha tenido la misma fecha y hora, de la vigente a la primera. Vacía si la tasa no existe.</summary>
    public Task<IReadOnlyList<RateRecord>> ListHistoryAsync(Guid rateId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<RateRecord>>(
            async ct =>
            {
                var slot = await db.Rates.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rateId, ct);
                if (slot is null)
                {
                    return [];
                }

                var rates = await db.Rates
                    .Where(r => r.FromCurrency == slot.FromCurrency && r.ToCurrency == slot.ToCurrency && r.RateType == slot.RateType &&
                                r.ValueDate == slot.ValueDate && r.ValueTime == slot.ValueTime)
                    .ToListAsync(ct);

                // La cadena, y no la fecha de registro: dos relojes podrían no coincidir.
                var byReplaced = rates.Where(r => r.ReplacesId is not null).ToDictionary(r => r.ReplacesId!.Value);
                var history = new List<RateRecord>();
                for (var rate = rates.SingleOrDefault(r => r.ReplacesId is null); rate is not null;)
                {
                    var next = byReplaced.GetValueOrDefault(rate.Id);
                    history.Insert(0, Record(rate, isCurrent: next is null));
                    rate = next;
                }

                return history;
            },
            cancellationToken);

    /// <summary>La que se acaba de guardar.</summary>
    public RateRecord Saved(ExchangeRate rate) => Record(rate, isCurrent: true);

    private RateRecord Record(ExchangeRate rate, bool isCurrent)
    {
        var entry = db.Entry(rate);
        return new RateRecord(
            rate,
            entry.Property<DateTimeOffset>(AuditColumns.CreatedAt).CurrentValue,
            entry.Property<Guid>(AuditColumns.CreatedBy).CurrentValue,
            isCurrent);
    }
}
