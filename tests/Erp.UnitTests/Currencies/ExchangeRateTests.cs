using Erp.Modules.Currencies.Domain;

namespace Erp.UnitTests.Currencies;

public sealed class ExchangeRateTests
{
    private static readonly RateSlot Slot = new("USD", "VES", "official", new DateOnly(2026, 3, 2), TimeOnly.MinValue);

    [Theory]
    [InlineData("935.4819")]
    [InlineData("0.0000000001")]
    [InlineData("99999999999999.9999999999")]
    public void A_rate_keeps_every_decimal(string rate)
    {
        var value = decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture);

        ExchangeRate.Register(Slot, value, null, null).Value.Rate.ShouldBe(value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.00000000001")]
    [InlineData("100000000000000")]
    public void A_rate_that_does_not_fit_is_rejected_instead_of_rounded(string rate) =>
        ExchangeRate.Register(Slot, decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture), null, null)
            .Error.ShouldBe(CurrencyErrors.RateInvalid);

    [Fact]
    public void A_rate_needs_two_currencies_and_a_time_without_fractions()
    {
        ExchangeRate.Register(Slot with { To = "USD" }, 1, null, null).Error.ShouldBe(CurrencyErrors.SameCurrency);
        ExchangeRate.Register(Slot with { ValueTime = new TimeOnly(1) }, 1, null, null).Error.ShouldBe(CurrencyErrors.TimeInvalid);
    }

    [Fact]
    public void Correcting_creates_another_rate_and_leaves_the_first_as_it_was()
    {
        var wrong = ExchangeRate.Register(Slot, 93.5m, "source", null).Value;

        var right = wrong.Correct(935m, " Error de tecleo ").Value;

        (wrong.Rate, wrong.Source).ShouldBe((93.5m, RateSource.Automatic));
        (right.Rate, right.ReplacesId, right.Reason, right.Source).ShouldBe((935m, wrong.Id, "Error de tecleo", RateSource.Manual));
        right.Slot.ShouldBe(wrong.Slot);
        right.Id.ShouldNotBe(wrong.Id);
        wrong.Correct(935m, " ").Error.ShouldBe(CurrencyErrors.ReasonRequired);
        wrong.Correct(0, "x").Error.ShouldBe(CurrencyErrors.RateInvalid);
    }

    [Fact]
    public void An_annulled_slot_can_be_used_again()
    {
        var first = ExchangeRate.Register(Slot, 1, null, null).Value;
        ExchangeRate.Register(Slot, 2, null, first).Error.ShouldBe(CurrencyErrors.RateExists);

        var annulled = first.Annul("Fecha equivocada").Value;
        annulled.IsVoid.ShouldBeTrue();
        annulled.Correct(3, "x").Error.ShouldBe(CurrencyErrors.NotCurrent);

        ExchangeRate.Register(Slot, 2, null, annulled).Value.ReplacesId.ShouldBe(annulled.Id);
    }

    [Fact]
    public void The_automatic_source_updates_its_own_rates_but_never_those_of_a_user()
    {
        var automatic = ExchangeRate.Register(Slot, 1, "source", null).Value;

        automatic.Refresh(1, "source").ShouldBeNull("Es la misma tasa.");
        var updated = automatic.Refresh(2, "source").ShouldNotBeNull();
        (updated.Rate, updated.ReplacesId, updated.Source).ShouldBe((2m, automatic.Id, RateSource.Automatic));

        updated.Correct(5, "Acordada").Value.Refresh(2, "source").ShouldBeNull();
        updated.Annul("No aplica").Value.Refresh(2, "source").ShouldBeNull();
    }
}
