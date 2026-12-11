using System.Reflection;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.ValueObjects;
using static Erp.UnitTests.SharedKernel.ValueObjects.TestCurrencies;

namespace Erp.UnitTests.SharedKernel.ValueObjects;

public sealed class MoneyTests
{
    // ---------- Suma ----------

    [Fact]
    public void Add_same_currency_sums_amounts()
    {
        var result = new Money(100.25m, Usd).Add(new Money(50.10m, Usd));

        result.ShouldBe(new Money(150.35m, Usd));
    }

    [Fact]
    public void Plus_operator_is_equivalent_to_Add()
    {
        var a = new Money(1.5m, Usd);
        var b = new Money(2.25m, Usd);

        (a + b).ShouldBe(Money.Add(a, b));
    }

    [Fact]
    public void Add_is_exact_where_binary_floating_point_is_not()
    {
        // 0.1 + 0.2 != 0.3 en double; con decimal es exacto.
        var result = new Money(0.1m, Usd) + new Money(0.2m, Usd);

        result.Amount.ShouldBe(0.3m);
    }

    [Fact]
    public void Add_does_not_round_implicitly()
    {
        var result = new Money(0.005m, Usd) + new Money(0.004m, Usd);

        result.Amount.ShouldBe(0.009m);
        result.IsRounded.ShouldBeFalse();
    }

    [Fact]
    public void Adding_zero_returns_same_amount()
    {
        var value = new Money(42.42m, Usd);

        (value + Money.Zero(Usd)).ShouldBe(value);
    }

    [Fact]
    public void Subtract_same_currency_can_go_negative()
    {
        var result = new Money(10m, Usd) - new Money(12.5m, Usd);

        result.Amount.ShouldBe(-2.5m);
    }

    // ---------- Misma moneda obligatoria ----------

    [Fact]
    public void Add_different_currencies_throws_currency_mismatch()
    {
        var usd = new Money(10m, Usd);
        var eur = new Money(10m, Eur);

        var ex = Should.Throw<DomainException>(() => usd + eur);

        ex.Error.Code.ShouldBe("money.currency_mismatch");
    }

    [Fact]
    public void Subtract_different_currencies_throws_currency_mismatch()
    {
        var ex = Should.Throw<DomainException>(() => new Money(10m, Usd) - new Money(1m, Eur));

        ex.Error.Code.ShouldBe("money.currency_mismatch");
    }

    [Fact]
    public void Same_code_with_different_definition_is_a_different_currency()
    {
        var twoDecimals = new Money(1m, new Currency("ABC", 2));
        var zeroDecimals = new Money(1m, new Currency("ABC", 0));

        Should.Throw<DomainException>(() => twoDecimals + zeroDecimals);
    }

    // ---------- Redondeo por decimales de la moneda ----------

    [Theory]
    [InlineData("10.125", "10.13")]
    [InlineData("10.124", "10.12")]
    [InlineData("-10.125", "-10.13")]
    [InlineData("0.005", "0.01")]
    [InlineData("99.995", "100.00")]
    public void Round_uses_currency_decimals_and_away_from_zero_by_default(string amount, string expected)
    {
        var rounded = new Money(decimal.Parse(amount, CultureInfoInvariant), Usd).Round();

        rounded.Amount.ShouldBe(decimal.Parse(expected, CultureInfoInvariant));
    }

    [Theory]
    [InlineData("2.5", "3")]
    [InlineData("1234.4999", "1234")]
    [InlineData("-0.5", "-1")]
    public void Round_currency_without_decimals_rounds_to_integer(string amount, string expected)
    {
        var rounded = new Money(decimal.Parse(amount, CultureInfoInvariant), NoDecimals).Round();

        rounded.Amount.ShouldBe(decimal.Parse(expected, CultureInfoInvariant));
    }

    [Fact]
    public void Round_currency_with_three_decimals()
    {
        new Money(1.23456m, ThreeDecimals).Round().Amount.ShouldBe(1.235m);
    }

    [Theory]
    [InlineData("10.125", "10.12")]
    [InlineData("10.135", "10.14")]
    public void Round_honours_the_currency_rounding_policy(string amount, string expected)
    {
        var rounded = new Money(decimal.Parse(amount, CultureInfoInvariant), HalfEven).Round();

        rounded.Amount.ShouldBe(decimal.Parse(expected, CultureInfoInvariant));
    }

    [Fact]
    public void Round_with_explicit_policy_overrides_currency_policy()
    {
        new Money(10.125m, Usd).Round(MidpointRounding.ToZero).Amount.ShouldBe(10.12m);
    }

    [Fact]
    public void Round_is_idempotent()
    {
        var once = new Money(7.777m, Usd).Round();

        once.Round().ShouldBe(once);
        once.IsRounded.ShouldBeTrue();
    }

    [Fact]
    public void Multiply_then_round_line_total()
    {
        // 3 unidades a 0.335 = 1.005 -> 1.01 (AwayFromZero)
        var lineTotal = new Money(0.335m, Usd).Multiply(3m).Round();

        lineTotal.Amount.ShouldBe(1.01m);
    }

    [Fact]
    public void Sum_of_rounded_lines_can_differ_from_rounded_sum_and_must_be_explicit()
    {
        var line = new Money(0.335m, Usd);

        var sumOfRounded = line.Round() + line.Round() + line.Round();
        var roundedSum = (line + line + line).Round();

        sumOfRounded.Amount.ShouldBe(1.02m);
        roundedSum.Amount.ShouldBe(1.01m);
    }

    // ---------- Moneda válida ----------

    [Theory]
    [InlineData("")]
    [InlineData("us")]
    [InlineData("usd")]
    [InlineData("US1")]
    [InlineData("USDD")]
    public void Currency_requires_three_uppercase_letters(string code)
    {
        var ex = Should.Throw<DomainException>(() => new Currency(code, 2));

        ex.Error.Code.ShouldBe("money.currency.invalid_code");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void Currency_decimal_places_must_fit_money_column_scale(int decimals)
    {
        var ex = Should.Throw<DomainException>(() => new Currency("USD", decimals));

        ex.Error.Code.ShouldBe("money.currency.invalid_decimal_places");
    }

    // ---------- Nunca double ----------

    [Theory]
    [InlineData(typeof(Money))]
    [InlineData(typeof(Currency))]
    [InlineData(typeof(Quantity))]
    public void Value_object_never_exposes_float_or_double(Type type)
    {
        FloatingPointUsages(type).ShouldBeEmpty();
    }

    [Fact]
    public void SharedKernel_public_api_never_exposes_float_or_double()
    {
        var violations = typeof(Money).Assembly.GetExportedTypes().SelectMany(FloatingPointUsages).ToList();

        violations.ShouldBeEmpty();
    }

    [Fact]
    public void Amount_is_decimal()
    {
        typeof(Money).GetProperty(nameof(Money.Amount))!.PropertyType.ShouldBe(typeof(decimal));
    }

    private static readonly IFormatProvider CultureInfoInvariant = System.Globalization.CultureInfo.InvariantCulture;

    private static IEnumerable<string> FloatingPointUsages(Type type)
    {
        const BindingFlags flags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var field in type.GetFields(flags).Where(f => IsFloatingPoint(f.FieldType)))
        {
            yield return $"{type.Name}.{field.Name} (campo)";
        }

        foreach (var property in type.GetProperties(flags).Where(p => IsFloatingPoint(p.PropertyType)))
        {
            yield return $"{type.Name}.{property.Name} (propiedad)";
        }

        foreach (var method in type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)))
        {
            if (method is MethodInfo info && IsFloatingPoint(info.ReturnType))
            {
                yield return $"{type.Name}.{method.Name} (retorno)";
            }

            foreach (var parameter in method.GetParameters().Where(p => IsFloatingPoint(p.ParameterType)))
            {
                yield return $"{type.Name}.{method.Name}({parameter.Name})";
            }
        }
    }

    private static bool IsFloatingPoint(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? (type.IsByRef ? type.GetElementType()! : type);
        return underlying == typeof(double) || underlying == typeof(float) || underlying == typeof(Half);
    }
}
