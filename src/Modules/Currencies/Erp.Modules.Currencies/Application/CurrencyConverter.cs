using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Currencies.Domain;
using Erp.SharedKernel.Results;
using Erp.SharedKernel.ValueObjects;

namespace Erp.Modules.Currencies.Application;

internal sealed class CurrenciesApi(ICurrencySettingsRepository settings) : ICurrenciesApi
{
    public async Task<Currency?> FindAsync(string code, CancellationToken cancellationToken)
    {
        if (IsoCurrencies.Find(code) is not { } decimalPlaces)
        {
            return null;
        }

        return (await settings.FindCurrencyAsync(code, cancellationToken))?.ToCurrency() ?? new Currency(code, decimalPlaces);
    }

    public async Task<IReadOnlyList<Currency>> ListEnabledAsync(CancellationToken cancellationToken) =>
        [.. (await settings.ListCurrenciesAsync(cancellationToken)).Where(c => c.IsActive).Select(c => c.ToCurrency())];
}

internal sealed class CurrencyConverter(ICurrenciesApi currencies, IExchangeRateRepository rates) : ICurrencyConverter
{
    public async Task<Result<CurrencyConversion>> ConvertAsync(ConversionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (IsoCurrencies.Find(request.From) is null)
        {
            return Result.Failure<CurrencyConversion>(CurrencyErrors.NotFound.With("currency", request.From));
        }

        if (await currencies.FindAsync(request.To, cancellationToken) is not { } target)
        {
            return Result.Failure<CurrencyConversion>(CurrencyErrors.NotFound.With("currency", request.To));
        }

        if (request.From == request.To)
        {
            return Conversion.Same(request.Amount, target);
        }

        var rate = await rates.FindLatestAsync(
            request.From, request.To, request.RateType, request.Date, request.Time, cancellationToken);
        return rate is null
            ? Result.Failure<CurrencyConversion>(CurrencyErrors.NotAvailable.With("from", request.From).With("to", request.To))
            : Conversion.Convert(request.Amount, target, rate, request.Date);
    }
}
