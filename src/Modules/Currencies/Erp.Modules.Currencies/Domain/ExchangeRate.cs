using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Currencies.Domain;

public enum RateSource
{
    Manual = 1,
    Automatic = 2,
}

/// <summary>Monedas, tipo, fecha y hora de una tasa: solo una rige en cada combinación.</summary>
public sealed record RateSlot(string From, string To, string RateType, DateOnly ValueDate, TimeOnly ValueTime);

/// <summary>
/// Una unidad de <see cref="FromCurrency"/> vale <see cref="Rate"/> de <see cref="ToCurrency"/> desde una fecha y hora local.
/// No cambia nunca: corregirla o anularla crea otra que la reemplaza, y los documentos conservan la que usaron.
/// </summary>
public sealed class ExchangeRate : TenantOwnedEntity<Guid>
{
    /// <summary>Los de <c>numeric(24,10)</c>: con más, la base redondearía sin avisar.</summary>
    public const int DecimalPlaces = 10;

    public const int ReasonMaxLength = 500;

    /// <summary>Catorce enteros, el resto de <c>numeric(24,10)</c>.</summary>
    private const decimal Limit = 100_000_000_000_000m;

    private ExchangeRate(
        Guid id, string fromCurrency, string toCurrency, string rateType, DateOnly valueDate, TimeOnly valueTime, decimal rate,
        RateSource source, string? providerCode, Guid? replacesId, string? reason, bool isVoid)
        : base(id)
    {
        FromCurrency = fromCurrency;
        ToCurrency = toCurrency;
        RateType = rateType;
        ValueDate = valueDate;
        ValueTime = valueTime;
        Rate = rate;
        Source = source;
        ProviderCode = providerCode;
        ReplacesId = replacesId;
        Reason = reason;
        IsVoid = isVoid;
    }

    public string FromCurrency { get; private set; }

    public string ToCurrency { get; private set; }

    public string RateType { get; private set; }

    public DateOnly ValueDate { get; private set; }

    public TimeOnly ValueTime { get; private set; }

    public decimal Rate { get; private set; }

    public RateSource Source { get; private set; }

    public string? ProviderCode { get; private set; }

    /// <summary>La que regía antes en la misma fecha y hora.</summary>
    public Guid? ReplacesId { get; private set; }

    public string? Reason { get; private set; }

    /// <summary>Anula la que reemplaza: a esa fecha y hora no hay tasa.</summary>
    public bool IsVoid { get; private set; }

    public RateSlot Slot => new(FromCurrency, ToCurrency, RateType, ValueDate, ValueTime);

    /// <summary>Tasa nueva.</summary>
    /// <param name="slot">Monedas, tipo, fecha y hora.</param>
    /// <param name="rate">Valor.</param>
    /// <param name="providerCode">Fuente automática; <c>null</c> = la cargó un usuario.</param>
    /// <param name="current">La que ocupa esa fecha y hora: solo puede ser una anulada.</param>
    public static Result<ExchangeRate> Register(RateSlot slot, decimal rate, string? providerCode, ExchangeRate? current)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (current is { IsVoid: false })
        {
            return Result.Failure<ExchangeRate>(CurrencyErrors.RateExists);
        }

        return Validate(slot, rate) is { } error
            ? Result.Failure<ExchangeRate>(error)
            : Result.Success(New(slot, rate, providerCode, current?.Id, null, isVoid: false));
    }

    /// <summary>Valor correcto, escrito por un usuario.</summary>
    public Result<ExchangeRate> Correct(decimal rate, string? reason) =>
        Validate(Slot, rate) is { } error ? Result.Failure<ExchangeRate>(error) : Replace(rate, reason, isVoid: false);

    /// <summary>La quita, p. ej. porque se cargó en una fecha equivocada.</summary>
    public Result<ExchangeRate> Annul(string? reason) => Replace(Rate, reason, isVoid: true);

    /// <summary>La fuente automática publicó otro valor. Nunca pisa lo que decidió un usuario: entonces devuelve <c>null</c>.</summary>
    public ExchangeRate? Refresh(decimal rate, string providerCode) =>
        Source == RateSource.Manual || Rate == rate || Validate(Slot, rate) is not null
            ? null
            : New(Slot, rate, providerCode, Id, null, isVoid: false);

    private static Error? Validate(RateSlot slot, decimal rate)
    {
        if (slot.From == slot.To)
        {
            return CurrencyErrors.SameCurrency;
        }

        if (slot.ValueTime.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            return CurrencyErrors.TimeInvalid;
        }

        return rate is > 0 and < Limit && decimal.Round(rate, DecimalPlaces) == rate ? null : CurrencyErrors.RateInvalid;
    }

    private static ExchangeRate New(
        RateSlot slot, decimal rate, string? providerCode, Guid? replacesId, string? reason, bool isVoid) =>
        new(
            Guid.CreateVersion7(), slot.From, slot.To, slot.RateType, slot.ValueDate, slot.ValueTime, rate,
            providerCode is null ? RateSource.Manual : RateSource.Automatic, providerCode, replacesId, reason, isVoid);

    private Result<ExchangeRate> Replace(decimal rate, string? reason, bool isVoid)
    {
        if (IsVoid)
        {
            return Result.Failure<ExchangeRate>(CurrencyErrors.NotCurrent);
        }

        return reason?.Trim() is { Length: > 0 and <= ReasonMaxLength } trimmed
            ? Result.Success(New(Slot, rate, null, Id, trimmed, isVoid))
            : Result.Failure<ExchangeRate>(CurrencyErrors.ReasonRequired);
    }
}
