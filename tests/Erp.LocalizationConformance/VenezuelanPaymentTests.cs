using System.Globalization;
using System.Text.Json;

namespace Erp.LocalizationConformance;

/// <summary>El IGTF se calcula al cobrar, no en la factura: los casos dorados no llegan hasta él.</summary>
public sealed class VenezuelanPaymentTests(ConformanceApi api)
{
    private static readonly SampleCompany Special = new() { Ext = new Dictionary<string, string> { ["ve.taxpayer_class"] = "special" } };

    /// <summary>100 USD a 900 Bs (tasa de ejemplo) y 5.000 Bs.</summary>
    [Fact]
    public async Task A_special_taxpayer_collects_it_only_on_the_part_received_in_foreign_currency()
    {
        using var company = await CompanyAsync(Special);

        var receipt = await PayAsync(company, "receipts", ("cash", "100", "USD"), ("transfer", "5000", "VES"));

        var tax = receipt.GetProperty("taxes").EnumerateArray().ShouldHaveSingleItem();
        (tax.GetProperty("taxCode").GetString(), Number(tax, "rate"), Number(tax, "amount")).ShouldBe(("igtf", 3m, 3m));
    }

    [Theory]
    [InlineData("transfer", 3)]
    [InlineData("other", 3)]
    [InlineData("card", 0)]
    [InlineData("check", 0)]
    public async Task It_depends_on_how_the_foreign_currency_arrives(string method, decimal expected)
    {
        using var company = await CompanyAsync(Special);

        Taxes(await PayAsync(company, "receipts", (method, "100", "USD"))).ShouldBe(expected);
    }

    [Fact]
    public async Task Other_taxpayers_do_not_collect_it_and_nobody_does_when_paying()
    {
        using var regular = await CompanyAsync(null);
        Taxes(await PayAsync(regular, "receipts", ("cash", "100", "USD"))).ShouldBe(0m);

        using var special = await CompanyAsync(Special);
        Taxes(await PayAsync(special, "disbursements", ("cash", "100", "USD"))).ShouldBe(0m);
    }

    private async Task<ConformanceCompany> CompanyAsync(SampleCompany? changes)
    {
        var company = await ConformanceCompany.CreateAsync(api, "ve", changes);
        await company.Stock.NumberAsync("receivables.receipt", "RC", company.Company, company.Branch);
        await company.Stock.NumberAsync("receivables.disbursement", "CE", company.Company, company.Branch);
        await company.RegisterRatesAsync([new GoldenRate("USD", "official", company.Stock.Today, 900m)]);
        return company;
    }

    private static Task<JsonElement> PayAsync(
        ConformanceCompany company, string route, params (string Method, string Amount, string Currency)[] lines) =>
        company.SendAsync("POST", $"/api/v1/receivables/{route}", new
        {
            branchId = company.Branch,
            partyId = company.Party,
            currency = "USD",
            date = company.Stock.Today,
            lines = lines.Select(l => new { method = l.Method, amount = l.Amount, currency = l.Currency }),
            applications = Array.Empty<object>(),
        });

    private static decimal Taxes(JsonElement payment) => payment.GetProperty("taxes").EnumerateArray().Sum(t => Number(t, "amount"));

    private static decimal Number(JsonElement item, string field) => item.GetProperty(field) is { ValueKind: JsonValueKind.Number } number
        ? number.GetDecimal()
        : decimal.Parse(item.GetProperty(field).GetString()!, CultureInfo.InvariantCulture);
}
