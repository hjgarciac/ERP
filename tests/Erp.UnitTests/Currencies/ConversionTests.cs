using Erp.Modules.Currencies.Domain;
using Erp.SharedKernel.ValueObjects;
using FsCheck;
using FsCheck.Fluent;

namespace Erp.UnitTests.Currencies;

public sealed class ConversionTests
{
    private static readonly DateOnly Day = new(2026, 3, 2);

    private static readonly Currency Usd = Of("USD");
    private static readonly Currency Ves = Of("VES");

    [Theory]
    [InlineData("USD", "VES", "935.4819", "12.34", "11543.85")]
    [InlineData("USD", "CLP", "950.55", "10.01", "9515")]
    [InlineData("USD", "KWD", "0.3075", "10.01", "3.078")]
    [InlineData("USD", "VES", "4000.5", "-1.01", "-4040.51")]
    public void An_amount_is_rounded_to_the_decimals_of_the_target_currency(
        string from, string to, string rate, string amount, string expected)
    {
        var result = Conversion.Convert(Number(amount), Of(to), Rate(from, to, Number(rate)), Day).Value;

        result.Amount.Amount.ShouldBe(Number(expected));
        result.ExactAmount.ShouldBe(Number(amount) * Number(rate));
        result.Rate!.Inverted.ShouldBeFalse();
    }

    [Fact]
    public void The_opposite_direction_divides_by_the_registered_rate()
    {
        var rate = Rate("USD", "VES", 935.4819m);

        var result = Conversion.Convert(935.4819m, Usd, rate, Day).Value;

        (result.ExactAmount, result.Amount.Amount, result.Rate!.Inverted, result.Rate.Rate).ShouldBe((1m, 1m, true, 935.4819m));
    }

    [Theory]
    [InlineData(RoundingPolicy.HalfUp, "0.13")]
    [InlineData(RoundingPolicy.HalfEven, "0.12")]
    [InlineData(RoundingPolicy.Down, "0.12")]
    public void The_rounding_policy_of_the_tenant_decides_the_midpoint(RoundingPolicy rounding, string expected)
    {
        var target = EnabledCurrency.Create("EUR", null, rounding, true).Value.ToCurrency();

        Conversion.Convert(0.25m, target, Rate("USD", "EUR", 0.5m), Day).Value.Amount.Amount.ShouldBe(Number(expected));
    }

    [Fact]
    public void A_rate_of_another_day_is_reported_with_its_age()
    {
        var rate = Rate("USD", "VES", 10);

        var same = Conversion.Convert(1, Ves, rate, Day).Value.Rate!;
        (same.AgeInDays, same.IsStale).ShouldBe((0, false));
        var monday = Conversion.Convert(1, Ves, rate, Day.AddDays(3)).Value.Rate!;
        (monday.AgeInDays, monday.IsStale).ShouldBe((3, true));
    }

    [Fact]
    public void An_amount_that_does_not_fit_is_an_error_and_not_an_exception()
    {
        Conversion.Convert(999_999_999_999_999m, Ves, Rate("USD", "VES", 99_999_999_999_999m), Day).Error.ShouldBe(CurrencyErrors.OutOfRange);
        Conversion.Convert(1_000_000m, Ves, Rate("USD", "VES", 1_000_000_000m), Day).Error.ShouldBe(CurrencyErrors.OutOfRange);
        Conversion.Convert(1_000_000_000_000m, Usd, Rate("USD", "VES", 0.0000000001m), Day).Error.ShouldBe(CurrencyErrors.OutOfRange);
    }

    /// <summary>De ida y vuelta se recupera el importe, salvo lo que se perdió al redondear la ida.</summary>
    [Fact]
    public void Round_trip_returns_the_amount_within_the_rounding_of_each_step()
    {
        var cases =
            from cents in Gen.Choose(-100_000_000, 100_000_000)
            from units in Gen.Choose(1, 2_000_000_000)
            from scale in Gen.Choose(0, 10)
            from target in Gen.Elements("CLP", "VES", "KWD")
            select (Amount: cents / 100m, Rate: units / Power(scale), Target: target);

        Check.One(
            Config.QuickThrowOnFailure.WithMaxTest(1000),
            Prop.ForAll(cases.ToArbitrary(), c =>
            {
                var target = Of(c.Target);
                var rate = Rate("USD", c.Target, c.Rate);
                var there = Conversion.Convert(c.Amount, target, rate, Day);
                if (there.IsFailure)
                {
                    return true;
                }

                var back = Conversion.Convert(there.Value.Amount.Amount, Usd, rate, Day);
                var tolerance = (0.5m / Power(target.DecimalPlaces) / c.Rate) + 0.005m;
                return back.IsFailure || Math.Abs(back.Value.Amount.Amount - c.Amount) <= tolerance;
            }));
    }

    [Fact]
    public void The_catalog_gives_the_standard_decimals_and_the_tenant_can_only_lower_them()
    {
        (IsoCurrencies.Find("COP"), IsoCurrencies.Find("JPY"), IsoCurrencies.Find("KWD"), IsoCurrencies.Find("CLF")).ShouldBe((2, 0, 3, 4));
        IsoCurrencies.Find("cop").ShouldBeNull();
        IsoCurrencies.All.ShouldAllBe(c => c.Code.Length == 3);

        EnabledCurrency.Create("COP", 0, RoundingPolicy.HalfUp, true).Value.ToCurrency().DecimalPlaces.ShouldBe(0);
        EnabledCurrency.Create("COP", 3, RoundingPolicy.HalfUp, true).Error.Code.ShouldBe(CurrencyErrors.DecimalPlacesInvalid.Code);
        EnabledCurrency.Create("XXX", null, RoundingPolicy.HalfUp, true).Error.Code.ShouldBe(CurrencyErrors.NotFound.Code);
    }

    private static decimal Power(int exponent) => Enumerable.Repeat(10m, exponent).Aggregate(1m, (a, b) => a * b);

    private static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static Currency Of(string code) => EnabledCurrency.Create(code, null, RoundingPolicy.HalfUp, true).Value.ToCurrency();

    private static ExchangeRate Rate(string from, string to, decimal rate) =>
        ExchangeRate.Register(new RateSlot(from, to, "official", Day, TimeOnly.MinValue), rate, null, null).Value;
}
