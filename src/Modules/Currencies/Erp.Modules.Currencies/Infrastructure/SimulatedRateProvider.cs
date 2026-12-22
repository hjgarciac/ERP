using Erp.Localization.Abstractions.Rates;
using Erp.Modules.Currencies.Contracts;

namespace Erp.Modules.Currencies.Infrastructure;

/// <summary>Tasas inventadas, siempre las mismas para cada día. Solo para desarrollo y pruebas; como muchas fuentes, calla el fin de semana.</summary>
internal sealed class SimulatedRateProvider : IExchangeRateProvider
{
    public const string ProviderCode = "simulated";

    private static readonly (string From, string To, decimal Base)[] Pairs =
    [
        ("USD", "COP", 4000.1234m),
        ("EUR", "COP", 4500.5678m),
        ("USD", "VES", 935.4819m),
        ("EUR", "USD", 1.1025m),
    ];

    public string Code => ProviderCode;

    public Task<IReadOnlyList<ProvidedRate>> GetRatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays)
            .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
        return Task.FromResult<IReadOnlyList<ProvidedRate>>(
            [.. days.SelectMany(d => Pairs.Select(p => new ProvidedRate(p.From, p.To, d, TimeOnly.MinValue, On(p.Base, d))))]);
    }

    /// <summary>Oscila hasta un 3 % alrededor de la base.</summary>
    private static decimal On(decimal value, DateOnly date) =>
        decimal.Round(value * (1 + (((date.DayNumber * 37 % 61) - 30) / 1000m)), 4, MidpointRounding.AwayFromZero);
}
