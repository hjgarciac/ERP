using System.Net;
using Erp.Documents.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.LocalizationConformance;

/// <summary>Lo que se imprime en Venezuela, con documentos emitidos por la Api.</summary>
public sealed class VenezuelanInvoiceTests(ConformanceApi api)
{
    [Theory]
    [InlineData("sales.invoice", "Factura")]
    [InlineData("sales.credit_note", "Nota de crédito")]
    [InlineData("sales.debit_note", "Nota de débito")]
    public async Task Prints_both_rif_the_tax_and_that_it_has_no_fiscal_validity(string type, string title)
    {
        var company = await api.CompanyAsync("ve");
        var issued = await new DocumentFlows(company).IssueAsync(type);

        var html = await DocumentFlows.WithDocumentAsync(company, type, issued.Id, async (services, _, document, ct) =>
            WebUtility.HtmlDecode(await services.GetRequiredService<DocumentHtmlRenderer>().RenderAsync(document, "es-CO", 2, ct)));

        html.ShouldContain($"<h1>{title}</h1>");
        html.ShouldContain("J12345678-");
        html.ShouldContain("RIF J87654321-");
        html.ShouldContain("IVA 16 %");
        html.ShouldContain("Contribuyente ordinario");
        html.ShouldContain("Documento de prueba, sin validez fiscal.");
        html.ShouldNotContain("localization.", Case.Sensitive, "Un texto sin traducir se imprimiría con su clave.");
        html.ShouldNotContain("Total en bolívares", Case.Sensitive, "Solo hace falta en un documento en divisa.");
    }
}
