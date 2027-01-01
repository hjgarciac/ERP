using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Modules.Purchasing.Infrastructure;
using Erp.Modules.Sales.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.LocalizationConformance;

/// <summary>Ejecuta todos los <c>Golden/*.json</c> con el motor de documentos y las reglas publicadas del paquete.</summary>
public sealed class GoldenCaseTests(ConformanceApi api)
{
    [Theory]
    [MemberData(nameof(GoldenFiles.CaseNames), MemberType = typeof(GoldenFiles))]
    public async Task Golden_case(string file)
    {
        var golden = GoldenFiles.Cases[file];
        await ShouldMatchAsync(await api.CompanyAsync(golden.Package, golden.Company, golden.Party, golden.Rates), golden);
    }

    /// <summary>La empresa, con el perfil que pide el caso, obtiene exactamente su resultado.</summary>
    internal static async Task ShouldMatchAsync(ConformanceCompany company, GoldenCase golden)
    {
        var currency = golden.Currency ?? company.Currency;
        currency.ShouldBe(company.Currency, "Los casos en otra moneda necesitan una tasa: aún no se admiten.");

        var calculated = await company.InScopeAsync((services, ct) => golden.DocumentType.Split('.')[0] switch
        {
            "sales" => CalculateAsync(services.GetRequiredService<DocumentEngine<SalesDbContext>>(), company, golden, ct),
            "purchasing" => CalculateAsync(services.GetRequiredService<DocumentEngine<PurchasingDbContext>>(), company, golden, ct),
            _ => throw new InvalidOperationException($"{golden.Description}: tipo de documento '{golden.DocumentType}' desconocido."),
        });

        var (result, expected) = (calculated, golden.Expected);
        (result.NetTotal, result.TaxTotal, result.WithholdingTotal, result.Total, result.PayableTotal)
            .ShouldBe((expected.Net, expected.Tax, expected.Withholding, expected.Total, expected.Payable), golden.Description);
        result.Taxes.Select(t => new GoldenTax(t.TaxCode, t.Rate, t.TaxBase, t.Amount, t.IsWithholding))
            .ShouldBe(expected.Taxes, ignoreOrder: true, golden.Description);
    }

    /// <summary>Sin guardar: el caso es de cálculo, y su fecha puede ser de un periodo cerrado.</summary>
    private static async Task<Document> CalculateAsync<TContext>(
        DocumentEngine<TContext> engine, ConformanceCompany company, GoldenCase golden, CancellationToken cancellationToken)
        where TContext : Erp.BuildingBlocks.Persistence.ModuleDbContext
    {
        var document = engine.CreateDraft(
            golden.DocumentType,
            new DocumentHeader(company.Company, company.Branch, company.Currency, company.Currency) { PartyId = company.Party, DocumentDate = golden.Date }).Value;
        foreach (var line in golden.Lines)
        {
            document.AddLine(new DocumentLineData("Artículo", line.Quantity, "unit", line.Quantity, line.UnitPrice)
            {
                TaxCategory = line.TaxCategory, DiscountPercent = line.DiscountPercent, PriceIncludesTax = line.PriceIncludesTax,
                WithholdingCategory = line.WithholdingCategory,
            }).IsSuccess.ShouldBeTrue();
        }

        var calculated = await engine.RecalculateAsync(document, cancellationToken);
        calculated.IsSuccess.ShouldBeTrue(calculated.IsFailure ? calculated.Error.Code : null);
        return document;
    }
}
