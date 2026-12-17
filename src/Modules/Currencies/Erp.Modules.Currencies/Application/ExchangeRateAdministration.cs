using Erp.Modules.Currencies.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Currencies.Application;

/// <summary>Tasas que carga un usuario.</summary>
internal sealed class ExchangeRateAdministration(
    IExchangeRateRepository rates, ICurrencySettingsRepository settings, CurrencySettings currencySettings)
{
    public Task<Result<ExchangeRate>> RegisterAsync(RateSlot slot, decimal rate, CancellationToken cancellationToken) =>
        rates.ExecuteExclusivelyAsync(
            async ct =>
            {
                var rules = await LoadRulesAsync(ct);
                if (rules.Check(slot) is { } error)
                {
                    return Result.Failure<ExchangeRate>(error);
                }

                var created = ExchangeRate.Register(slot, rate, null, await rates.FindCurrentAsync(slot, ct));
                if (created.IsSuccess)
                {
                    rates.Add(created.Value);
                    await rates.SaveChangesAsync(ct);
                }

                return created;
            },
            cancellationToken);

    public Task<Result<ExchangeRate>> CorrectAsync(Guid rateId, decimal rate, string? reason, CancellationToken cancellationToken) =>
        ReplaceAsync(rateId, current => current.Correct(rate, reason), cancellationToken);

    public Task<Result<ExchangeRate>> AnnulAsync(Guid rateId, string? reason, CancellationToken cancellationToken) =>
        ReplaceAsync(rateId, current => current.Annul(reason), cancellationToken);

    /// <summary>Lo que debe cumplir una tasa respecto a la configuración y a las demás.</summary>
    public async Task<RateRules> LoadRulesAsync(CancellationToken cancellationToken) =>
        new(
            (await settings.ListCurrenciesAsync(cancellationToken)).Where(c => c.IsActive).Select(c => c.Code).ToHashSet(StringComparer.Ordinal),
            (await currencySettings.ListRateTypesAsync(cancellationToken)).Select(t => t.Code).ToHashSet(StringComparer.Ordinal),
            [.. await rates.ListDirectionsAsync(cancellationToken)]);

    private Task<Result<ExchangeRate>> ReplaceAsync(
        Guid rateId, Func<ExchangeRate, Result<ExchangeRate>> replace, CancellationToken cancellationToken) =>
        rates.ExecuteExclusivelyAsync(
            async ct =>
            {
                if (await rates.FindAsync(rateId, ct) is not { } rate)
                {
                    return Result.Failure<ExchangeRate>(CurrencyErrors.RateNotFound);
                }

                if (!await rates.IsCurrentAsync(rateId, ct))
                {
                    return Result.Failure<ExchangeRate>(CurrencyErrors.NotCurrent);
                }

                var replaced = replace(rate);
                if (replaced.IsSuccess)
                {
                    rates.Add(replaced.Value);
                    await rates.SaveChangesAsync(ct);
                }

                return replaced;
            },
            cancellationToken);
}

/// <summary>Lo que debe cumplir una tasa nueva.</summary>
/// <param name="Currencies">Monedas habilitadas.</param>
/// <param name="RateTypes">Tipos de tasa.</param>
/// <param name="Directions">Sentidos ya registrados; se amplía con lo que se va aceptando.</param>
internal sealed record RateRules(
    IReadOnlySet<string> Currencies, IReadOnlySet<string> RateTypes, HashSet<(string From, string To, string RateType)> Directions)
{
    /// <summary>Si cumple, anota su sentido para las siguientes de la misma operación.</summary>
    public Error? Check(RateSlot slot)
    {
        foreach (var code in new[] { slot.From, slot.To }.Where(code => !Currencies.Contains(code)))
        {
            return CurrencyErrors.NotEnabled.With("currency", code);
        }

        if (!RateTypes.Contains(slot.RateType))
        {
            return CurrencyErrors.RateTypeNotFound;
        }

        if (slot.From != slot.To && Directions.Contains((slot.To, slot.From, slot.RateType)))
        {
            return CurrencyErrors.OppositeExists.With("from", slot.To).With("to", slot.From);
        }

        Directions.Add((slot.From, slot.To, slot.RateType));
        return null;
    }
}
