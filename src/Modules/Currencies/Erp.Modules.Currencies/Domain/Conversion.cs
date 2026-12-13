using Erp.Modules.Currencies.Contracts;
using Erp.SharedKernel.Results;
using Erp.SharedKernel.ValueObjects;

namespace Erp.Modules.Currencies.Domain;

/// <summary>La cuenta de una conversión, con la tasa ya elegida.</summary>
internal static class Conversion
{
    /// <summary>Quince enteros: lo que cabe en <c>numeric(19,4)</c>.</summary>
    private const decimal AmountLimit = 1_000_000_000_000_000m;

    /// <summary>Convierte el importe a la moneda de destino.</summary>
    /// <param name="amount">Importe de origen.</param>
    /// <param name="target">Moneda de destino, con su redondeo.</param>
    /// <param name="rate">Tasa registrada entre las dos monedas, en cualquiera de los dos sentidos.</param>
    /// <param name="date">Fecha pedida.</param>
    public static Result<CurrencyConversion> Convert(decimal amount, Currency target, ExchangeRate rate, DateOnly date)
    {
        // Se divide por la tasa registrada en lugar de multiplicar por su inversa, que ya estaría redondeada.
        var inverted = rate.FromCurrency == target.Code;
        decimal exact;
        try
        {
            exact = inverted ? amount / rate.Rate : amount * rate.Rate;
        }
        catch (OverflowException)
        {
            return Result.Failure<CurrencyConversion>(CurrencyErrors.OutOfRange);
        }

        return Finish(exact, target, new AppliedRate(
            rate.Id, rate.FromCurrency, rate.ToCurrency, rate.RateType, rate.ValueDate, rate.ValueTime, rate.Rate, inverted,
            date.DayNumber - rate.ValueDate.DayNumber));
    }

    /// <summary>Misma moneda: solo redondea.</summary>
    public static Result<CurrencyConversion> Same(decimal amount, Currency currency) => Finish(amount, currency, null);

    private static Result<CurrencyConversion> Finish(decimal exact, Currency target, AppliedRate? rate)
    {
        var rounded = new Money(exact, target).Round();
        return Math.Abs(rounded.Amount) < AmountLimit
            ? Result.Success(new CurrencyConversion(exact, rounded, rate))
            : Result.Failure<CurrencyConversion>(CurrencyErrors.OutOfRange);
    }
}
