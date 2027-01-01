using System.Globalization;
using System.Text.Json;
using Erp.Documents.Taxes;

namespace Erp.LocalizationConformance;

/// <summary>
/// Unidades ligadas a una tasa, descuento de la base y datos de la empresa en los pagos (ADR-0039), con la plantilla <c>xx</c> y toda la
/// Api: lo que se emite se vuelve a calcular igual aunque la tasa cambie después.
/// </summary>
public sealed class LinkedUnitTests(ConformanceApi api)
{
    private static readonly SampleCompany Special = new() { Ext = new Dictionary<string, string> { ["xx.company_class"] = "special" } };

    [Fact]
    public async Task An_issued_document_keeps_the_value_of_the_unit_and_its_correction_uses_the_same()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "xx");
        await company.Stock.ScalarAsync<int>(
            "UPDATE catalog.products SET withholding_category = 'xx.fees' WHERE id = @Id RETURNING 1", new { company.Product.Id });
        var today = company.Stock.Today;
        await company.RegisterRatesAsync([new GoldenRate("EUR", "official", today, 1.5m)]);
        var flows = new DocumentFlows(company);

        // 3 × 19,99 = 59,97; la unidad vale 2 EUR × 1,5 = 3: (59,97 − 30) × 5 % = 1,4985.
        var invoice = await flows.IssueAsync("sales.invoice");
        Withheld(invoice).ShouldBe(1.5m);
        var kept = await KeptAsync(company, invoice);
        kept.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            v => (v.Unit, v.Value, v.Rate, v.RateDate).ShouldBe(("xx_indexed", 3m, 1.5m, today)),
            v => v.RateId.ShouldNotBeNull());

        // Otra tasa más tarde el mismo día: con ella el documento ya no llegaría al mínimo.
        await company.RegisterRatesAsync([new GoldenRate("EUR", "official", today, 4m, new TimeOnly(12, 0))]);
        (await RecalculatedAsync(company, invoice)).ShouldBe(1.5m, "Un emitido se calcula con lo que guardó.");
        var note = await flows.CreditAsync(invoice);
        Withheld(note).ShouldBe(1.5m, "La nota devuelve lo que retuvo la factura.");
        (await KeptAsync(company, note)).ShouldBe(kept);
        (await RecalculatedAsync(company, note)).ShouldBe(1.5m);

        // Un documento nuevo sí usa la nueva: 10 unidades de 8 son 80.
        var next = await flows.IssueAsync("sales.invoice");
        Withheld(next).ShouldBe(0m);
        (await KeptAsync(company, next)).Single().Value.ShouldBe(8m, "Hizo falta para comparar con el mínimo, así que también se guarda.");
    }

    [Fact]
    public async Task Without_a_rate_only_the_documents_that_need_the_unit_are_refused()
    {
        using var company = await ConformanceCompany.CreateAsync(api, "xx");
        var flows = new DocumentFlows(company);

        var plain = await flows.IssueAsync("sales.invoice");
        (await KeptAsync(company, plain)).ShouldBeEmpty();

        await company.Stock.ScalarAsync<int>(
            "UPDATE catalog.products SET withholding_category = 'xx.fees' WHERE id = @Id RETURNING 1", new { company.Product.Id });
        using var refused = await Erp.IntegrationTests.Identity.AccessTestData.SendAsync(company.Client, "POST", "/api/v1/sales/invoices", new
        {
            branchId = company.Branch,
            partyId = company.Party,
            warehouseId = company.Stock.A.WarehouseId,
            payment = new { kind = "credit", creditDays = 30 },
            lines = new[] { new { productId = company.Product.Id, quantity = "3" } },
            issue = true,
        });
        var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement;
        refused.IsSuccessStatusCode.ShouldBeFalse();
        problem.GetProperty("code").GetString()!.ShouldStartWith("currencies.");
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 0)]
    public async Task The_rules_of_payments_know_the_class_of_the_company(bool special, decimal expected)
    {
        using var company = await ConformanceCompany.CreateAsync(api, "xx", special ? Special : null);
        await company.Stock.NumberAsync("receivables.receipt", "RC", company.Company, company.Branch);
        await company.RegisterRatesAsync([new GoldenRate("EUR", "official", company.Stock.Today, 2m)]);

        // 100 EUR = 200: no llega a las 10 unidades fijas de la otra regla, que son 1.100.
        var receipt = await company.SendAsync("POST", "/api/v1/receivables/receipts", new
        {
            branchId = company.Branch,
            partyId = company.Party,
            currency = "EUR",
            date = company.Stock.Today,
            lines = new[] { new { method = "transfer", amount = "100", currency = "EUR" } },
            applications = Array.Empty<object>(),
        });

        receipt.GetProperty("taxes").EnumerateArray().Sum(t => Number(t.GetProperty("amount"))).ShouldBe(expected);
    }

    private static decimal Withheld(IssuedDocument document) => Number(document.Body.GetProperty("header").GetProperty("withholdingTotal"));

    private static decimal Number(JsonElement value) => value.ValueKind == JsonValueKind.Number
        ? value.GetDecimal()
        : decimal.Parse(value.GetString()!, CultureInfo.InvariantCulture);

    private static Task<IReadOnlyList<TaxUnitValue>> KeptAsync(ConformanceCompany company, IssuedDocument document) =>
        DocumentFlows.WithDocumentAsync(company, document.Type, document.Id, (_, _, stored, _) => Task.FromResult(stored.TaxUnitValues ?? []));

    private static Task<decimal> RecalculatedAsync(ConformanceCompany company, IssuedDocument document) =>
        DocumentFlows.WithDocumentAsync(company, document.Type, document.Id, async (_, engine, stored, ct) =>
        {
            var result = await engine.CalculateAsync(stored, ct);
            result.IsSuccess.ShouldBeTrue(result.IsFailure ? result.Error.Code : null);
            return result.Value.WithholdingTotal;
        });
}
