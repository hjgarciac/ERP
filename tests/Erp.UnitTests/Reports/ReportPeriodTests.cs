using Erp.Modules.Reports.Application;

namespace Erp.UnitTests.Reports;

public sealed class ReportPeriodTests
{
    private static readonly DateOnly Today = new(2026, 12, 25);

    [Fact]
    public void Without_dates_it_is_the_month_to_date() =>
        ReportPeriod.Create(null, null, Today).Value.ShouldBe(new ReportPeriod(new DateOnly(2026, 12, 1), Today));

    [Fact]
    public void With_only_the_end_it_starts_on_the_first_of_that_month() =>
        ReportPeriod.Create(null, new DateOnly(2026, 2, 10), Today).Value.From.ShouldBe(new DateOnly(2026, 2, 1));

    [Fact]
    public void A_single_day_is_valid() => ReportPeriod.Create(Today, Today, Today).IsSuccess.ShouldBeTrue();

    [Fact]
    public void It_cannot_end_before_it_starts() =>
        ReportPeriod.Create(Today, Today.AddDays(-1), Today).Error.Code.ShouldBe("reports.period_invalid");

    [Fact]
    public void The_longest_period_is_accepted_and_one_more_day_is_not()
    {
        ReportPeriod.Create(Today.AddDays(1 - ReportPeriod.MaxDays), Today, Today).IsSuccess.ShouldBeTrue();
        ReportPeriod.Create(Today.AddDays(-ReportPeriod.MaxDays), Today, Today).Error.Code.ShouldBe("reports.period_invalid");
    }
}
