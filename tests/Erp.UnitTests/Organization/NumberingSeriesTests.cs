using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;

namespace Erp.UnitTests.Organization;

public sealed class NumberingSeriesTests
{
    private static readonly Guid Company = Guid.CreateVersion7();
    private static readonly DateOnly From = new(2026, 1, 1);
    private static readonly DateOnly To = new(2026, 12, 31);

    private static readonly SeriesDetails Valid = new(
        "sales.invoice", "FV", "FV-", 1, 1000, null, From, To, true, 90, 30, true);

    [Fact]
    public void A_new_series_starts_at_the_beginning_of_its_range()
    {
        var series = Create(Valid with { RangeFrom = 500, Code = " fv ", Prefix = "fv-" });

        (series.NextNumber, series.Remaining, series.Code, series.Prefix).ShouldBe((500, 501, "FV", "FV-"));
        series.Unavailability(From).ShouldBeNull();
    }

    [Theory]
    [InlineData(0, 10L, null)]
    [InlineData(10, 9L, null)]
    [InlineData(1, NumberingSeries.MaxNumber + 1, null)]
    [InlineData(5, 10L, 4L)]
    [InlineData(5, 10L, 12L)]
    public void Impossible_ranges_are_rejected(long from, long? to, long? next) =>
        NumberingSeries.Create(Company, Guid.NewGuid(), Valid with { RangeFrom = from, RangeTo = to, NextNumber = next }).IsFailure.ShouldBeTrue();

    [Fact]
    public void Why_a_series_cannot_number_is_explained()
    {
        var series = Create(Valid);

        series.Unavailability(From.AddDays(-1))!.Code.ShouldBe(NumberingErrors.NotStarted.Code);
        series.Unavailability(To).ShouldBeNull("El último día todavía vale.");
        series.Unavailability(To.AddDays(1))!.Code.ShouldBe(NumberingErrors.Expired.Code);
        Create(Valid with { NextNumber = 1000 }).Unavailability(From).ShouldBeNull("El último número todavía vale.");
        Create(Valid with { NextNumber = 1001 }).Unavailability(From)!.Code.ShouldBe(NumberingErrors.Exhausted.Code);
        Create(Valid with { IsActive = false }).Unavailability(From)!.Code.ShouldBe(NumberingErrors.Inactive.Code);
    }

    [Theory]
    [InlineData(900, "2026-06-01", new SeriesAlert[0])]
    [InlineData(901, "2026-06-01", new[] { SeriesAlert.RunningOut })]
    [InlineData(1001, "2026-06-01", new[] { SeriesAlert.Exhausted })]
    [InlineData(1, "2026-11-30", new SeriesAlert[0])]
    [InlineData(1, "2026-12-01", new[] { SeriesAlert.Expiring })]
    [InlineData(1, "2027-01-01", new[] { SeriesAlert.Expired })]
    [InlineData(1001, "2027-01-01", new[] { SeriesAlert.Expired, SeriesAlert.Exhausted })]
    public void Alerts_start_exactly_at_the_configured_threshold(long next, string today, SeriesAlert[] expected) =>
        Create(Valid with { NextNumber = next }).Alerts(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(expected);

    [Fact]
    public void Without_limits_there_is_nothing_to_warn_about() =>
        Create(Valid with { RangeTo = null, ValidTo = null, NextNumber = 1_000_000 }).Alerts(new DateOnly(2099, 1, 1)).ShouldBeEmpty();

    [Fact]
    public void Two_series_overlap_only_if_a_number_could_be_repeated()
    {
        var series = Create(Valid with { RangeFrom = 1, RangeTo = 100 });

        series.Overlaps(Create(Valid with { RangeFrom = 100, RangeTo = 200 })).ShouldBeTrue();
        series.Overlaps(Create(Valid with { RangeFrom = 50, RangeTo = null })).ShouldBeTrue("Sin fin también ocupa hasta el último.");
        series.Overlaps(Create(Valid with { RangeFrom = 101, RangeTo = 200 })).ShouldBeFalse();
        series.Overlaps(Create(Valid with { Prefix = "OTRO" })).ShouldBeFalse();
        series.Overlaps(Create(Valid with { DocumentType = "sales.order" })).ShouldBeFalse();
        series.Overlaps(series).ShouldBeFalse();
        // Una inactiva solo ocupa lo que ya numeró.
        series.Overlaps(Create(Valid with { NextNumber = 1, IsActive = false })).ShouldBeFalse();
        series.Overlaps(Create(Valid with { NextNumber = 2, IsActive = false })).ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, null, "FV-7")]
    [InlineData(null, 4, "FV-0007")]
    [InlineData(NumberPeriod.Year, null, "FV-20267")]
    [InlineData(NumberPeriod.YearMonth, 8, "FV-20260300000007")]
    public void A_number_is_written_with_the_period_and_the_zeros_of_its_series(NumberPeriod? period, int? digits, string expected) =>
        new NumberFormat(period, digits).Write("FV-", 7, new DateOnly(2026, 3, 9)).ShouldBe(expected);

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(3)]
    public void The_digits_must_fit_every_number_of_the_range(int digits) =>
        NumberingSeries.Create(Company, Guid.NewGuid(), Valid with { Digits = digits }).IsFailure.ShouldBeTrue("El rango llega a 1000: cuatro cifras.");

    private static NumberingSeries Create(SeriesDetails details) => NumberingSeries.Create(Company, Guid.CreateVersion7(), details).Value;
}
