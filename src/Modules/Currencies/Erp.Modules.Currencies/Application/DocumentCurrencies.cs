using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Modules.Currencies.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Currencies.Application;

/// <summary>Monedas y tasas para el motor de documentos, sobre la configuración y el conversor del módulo.</summary>
internal sealed class DocumentCurrencies(ICurrenciesApi currencies, ICurrencyConverter converter) : IDocumentCurrencies
{
    /// <summary>Precisión de las tasas en BD: numeric(24,10).</summary>
    private const int RateDecimals = 10;

    public async Task<DocumentCurrency?> FindAsync(string code, CancellationToken cancellationToken) =>
        await currencies.FindAsync(code, cancellationToken) is { } currency ? new DocumentCurrency(currency) : null;

    public async Task<Result<FixedRate>> GetRateAsync(
        string from, string to, DateOnly date, TimeOnly time, string rateType, CancellationToken cancellationToken)
    {
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            return Result.Success(FixedRate.Same(rateType));
        }

        var converted = await converter.ConvertAsync(new ConversionRequest(1m, from, to, date, time, rateType), cancellationToken);
        if (converted.IsFailure)
        {
            return Result.Failure<FixedRate>(converted.Error);
        }

        var applied = converted.Value.Rate;
        var rate = applied is null
            ? 1m
            : Math.Round(applied.Inverted ? 1m / applied.Rate : applied.Rate, RateDecimals, MidpointRounding.ToEven);
        return Result.Success(new FixedRate(rate, applied?.Id, rateType, RateSources.Table, applied?.ValueDate));
    }
}
