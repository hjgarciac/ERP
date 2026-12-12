using System.Globalization;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.SharedKernel.ValueObjects;

/// <summary>
/// Importe monetario inmutable. Usa <see cref="decimal"/> (nunca float/double).
/// Las operaciones no redondean de forma implícita: el redondeo es explícito con <see cref="Round()"/>.
/// </summary>
public sealed record Money
{
    public Money(decimal amount, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        Amount = amount;
        Currency = currency;
    }

    public decimal Amount { get; }

    public Currency Currency { get; }

    public static Money Zero(Currency currency) => new(0m, currency);

    public static Money operator +(Money left, Money right) => Add(left, right);

    public static Money operator -(Money left, Money right) => Subtract(left, right);

    public static Money operator -(Money value) => Negate(value);

    public static Money Add(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount + right.Amount, left.Currency);
    }

    public static Money Subtract(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount - right.Amount, left.Currency);
    }

    public static Money Negate(Money value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Money(-value.Amount, value.Currency);
    }

    public Money Add(Money other) => Add(this, other);

    public Money Subtract(Money other) => Subtract(this, other);

    /// <summary>Multiplica por un factor exacto (cantidad, porcentaje...). No redondea.</summary>
    public Money Multiply(decimal factor) => new(Amount * factor, Currency);

    /// <summary>Redondea a los decimales de la moneda con su política de redondeo.</summary>
    public Money Round() => Round(Currency.Rounding);

    /// <summary>Redondea a los decimales de la moneda con una política explícita.</summary>
    public Money Round(MidpointRounding rounding) =>
        new(decimal.Round(Amount, Currency.DecimalPlaces, rounding), Currency);

    public bool IsRounded => decimal.Round(Amount, Currency.DecimalPlaces) == Amount;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Amount} {Currency.Code}");

    private static void EnsureSameCurrency(Money left, Money right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left.Currency != right.Currency)
        {
            throw new DomainException(Error.Validation(
                "money.currency_mismatch",
                $"No se pueden operar importes en monedas distintas ({left.Currency.Code} y {right.Currency.Code})."));
        }
    }
}
