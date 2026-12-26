using Erp.Modules.Reports.Infrastructure;
using Erp.Modules.Reports.Infrastructure.DataTransfer;

namespace Erp.UnitTests.Reports;

public sealed class ReportFigureTests
{
    [Fact]
    public void Turnover_of_two_in_a_month_leaves_half_a_month_of_stock() => TurnoverExport.DaysOfStock(30, 2m).ShouldBe(15m);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Without_sales_there_is_no_figure_for_the_days_of_stock(int turnover) =>
        TurnoverExport.DaysOfStock(30, turnover).ShouldBeNull();

    [Fact]
    public void Days_of_stock_are_rounded_to_one_decimal_away_from_zero() => TurnoverExport.DaysOfStock(1, 0.8m).ShouldBe(1.3m);

    [Fact]
    public void The_unit_cost_is_the_value_over_the_quantity() =>
        ValuationExport.UnitCost(new ValuationRow(Guid.NewGuid(), 3m, 10m)).ShouldBe(3.33333333m);

    [Fact]
    public void Value_left_without_quantity_has_no_unit_cost() =>
        ValuationExport.UnitCost(new ValuationRow(Guid.NewGuid(), 0m, 10m)).ShouldBeNull();

    [Fact]
    public void A_missing_option_uses_its_default_and_an_unknown_one_says_what_is_allowed()
    {
        ReportOptions.IsSecond("order", null, ReportOptions.Fastest, ReportOptions.Slowest).Value.ShouldBeFalse();
        ReportOptions.IsSecond("order", ReportOptions.Slowest, ReportOptions.Fastest, ReportOptions.Slowest).Value.ShouldBeTrue();

        var error = ReportOptions.IsSecond("order", "random", ReportOptions.Fastest, ReportOptions.Slowest).Error;

        error.Code.ShouldBe("reports.option_invalid");
    }
}
