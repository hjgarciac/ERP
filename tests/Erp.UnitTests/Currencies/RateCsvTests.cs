using Erp.Modules.Currencies.Application;

namespace Erp.UnitTests.Currencies;

public sealed class RateCsvTests
{
    [Theory]
    [InlineData("from,to,type,date,time,rate\nUSD,VES,official,2026-03-02,,935.4819", '.')]
    [InlineData("﻿from;to;type;date;time;rate\r\nusd;ves;OFFICIAL;2026-03-02;0:00;935,4819\r\n\r\n", ',')]
    [InlineData("rate,\"from\",to,type,time,date\n\"935,4819\",USD,VES,official,00:00:00,2026-03-02", ',')]
    public void Spreadsheet_variants_give_the_same_rate(string content, char separator)
    {
        var (rates, errors) = RateCsv.Read(content, separator);

        errors.ShouldBeEmpty();
        var rate = rates.ShouldHaveSingleItem();
        (rate.Slot.From, rate.Slot.To, rate.Slot.RateType, rate.Slot.ValueDate, rate.Slot.ValueTime, rate.Rate, rate.Line)
            .ShouldBe(("USD", "VES", "official", new DateOnly(2026, 3, 2), TimeOnly.MinValue, 935.4819m, 2));
    }

    [Theory]
    [InlineData("1.234,5", ',')]
    [InlineData("1,234.5", '.')]
    [InlineData("1.234", ',')]
    [InlineData("1,234", '.')]
    [InlineData("-1", '.')]
    [InlineData("1e3", '.')]
    [InlineData("", '.')]
    [InlineData("1.00000000000000000000000000001", '.')]
    public void A_number_that_could_be_misread_is_rejected(string number, char separator) =>
        RateCsv.Read($"from;to;type;date;time;rate\nUSD;VES;official;2026-03-02;;{number}", separator)
            .Errors.Single().Error.ShouldBe(ImportErrors.NumberInvalid);

    [Fact]
    public void Too_many_rows_or_none_are_rejected()
    {
        const string Header = "from;to;type;date;time;rate\n";
        RateCsv.Read(Header, '.').Errors.Single().Error.ShouldBe(ImportErrors.Empty);
        RateCsv.Read(Header + string.Concat(Enumerable.Repeat("x\n", RateCsv.MaxRows + 1)), '.')
            .Errors.Single().Error.ShouldBe(ImportErrors.TooManyRows);
    }
}
