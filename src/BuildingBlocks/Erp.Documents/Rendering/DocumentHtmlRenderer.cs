using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Erp.BuildingBlocks.Translations;
using Erp.Documents.Model;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Fluid;
using Fluid.Values;

namespace Erp.Documents.Rendering;

/// <summary>
/// Datos de otros módulos para la plantilla (nombre de la empresa, del tercero, leyendas del país...). Se agregan al modelo
/// bajo la clave que el proveedor elija.
/// </summary>
public interface IDocumentPrintDataSource
{
    Task AddAsync(Document document, IDictionary<string, object?> model, CancellationToken cancellationToken);
}

/// <summary>Arma el HTML de un documento con la plantilla de su país o la neutral del motor. Los textos visibles salen de las traducciones (filtro <c>t</c>).</summary>
public sealed class DocumentHtmlRenderer(
    ILocalizationExtensions localization, IEnumerable<IDocumentPrintDataSource> sources, TranslationCatalog translations)
{
    private const string DefaultTemplate = "Erp.Documents.Rendering.Templates.default.liquid";

    private static readonly FluidParser Parser = new();

    /// <summary>Escapa lo que es HTML, no las letras con tilde: el HTML queda legible y el PDF es el mismo.</summary>
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);
    private static readonly Lazy<string> Default = new(() =>
    {
        using var stream = typeof(DocumentHtmlRenderer).Assembly.GetManifestResourceStream(DefaultTemplate)
            ?? throw new InvalidOperationException($"Falta la plantilla incrustada {DefaultTemplate}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    public async Task<string> RenderAsync(Document document, string language, int decimals, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var package = (await localization.FindCompanyAsync(document.CompanyId, cancellationToken))?.Package;
        var request = new PrintTemplateRequest(package, document.CompanyId, document.DocumentType, document.FiscalStatus);
        var source = await localization.Get<IPrintTemplateProvider>(package).FindAsync(request, cancellationToken)
            ?? await localization.Get<IPrintTemplateProvider>(null).FindAsync(request, cancellationToken);
        if (!Parser.TryParse(source ?? Default.Value, out var template, out var error))
        {
            throw new InvalidOperationException($"La plantilla de {document.DocumentType} no es válida: {error}");
        }

        var model = Model(document, decimals);
        foreach (var data in sources)
        {
            await data.AddAsync(document, model, cancellationToken);
        }

        var numbers = NumbersOf(translations, language);
        var options = new TemplateOptionsBuilder()
            .AddFilter("t", (input, arguments, context) =>
            {
                var key = input.ToStringValue(context);
                return StringValue.Create(translations.Find(language, key) ?? key);
            })
            .AddFilter("amount", (input, arguments, context) =>
            {
                var places = (int)arguments.At(0).ToNumberValue(context);
                var text = input.ToNumberValue(context).ToString("N" + places.ToString(CultureInfo.InvariantCulture), numbers);
                return StringValue.Create(text);
            })
            .AddFilter("number", (input, arguments, context) =>
                StringValue.Create(input.ToNumberValue(context).ToString("#,##0.##########", numbers)))
            .AddFilter("qr", (input, arguments, context) => StringValue.Create(FiscalPrint.ToImage(input.ToStringValue(context))))
            .Build();
        var context = new TemplateContext(model, options);
        var html = await template.RenderAsync(context, Encoder);
        return FiscalPrint.IsSimulated(model)
            ? FiscalPrint.Mark(html, Encoder.Encode(translations.Find(language, FiscalPrint.SimulatedKey) ?? FiscalPrint.SimulatedKey))
            : html;
    }

    /// <summary>
    /// Separadores de los números en ese idioma. Salen de las traducciones porque los hosts corren en modo de globalización invariante.
    /// </summary>
    public static NumberFormatInfo NumbersOf(TranslationCatalog translations, string language)
    {
        ArgumentNullException.ThrowIfNull(translations);
        var numbers = (NumberFormatInfo)NumberFormatInfo.InvariantInfo.Clone();
        numbers.NumberDecimalSeparator = translations.Find(language, "documents.pdf.decimal_separator") ?? ".";
        numbers.NumberGroupSeparator = translations.Find(language, "documents.pdf.group_separator") ?? ",";
        return numbers;
    }

    /// <summary>Solo tipos simples, diccionarios y listas: la plantilla no puede llegar a nada más del dominio.</summary>
    internal static Dictionary<string, object?> Model(Document document, int decimals)
    {
        var lines = document.Lines.OrderBy(l => l.LineNumber).Select(l => (object?)new Dictionary<string, object?>
        {
            ["number"] = l.LineNumber,
            ["technical"] = l.Kind == DocumentLineKind.RoundingAdjustment,
            ["description"] = l.Description,
            ["quantity"] = l.Quantity,
            ["unit"] = l.Unit,
            ["unit_price"] = l.UnitPrice,
            ["discount"] = l.DiscountTotal,
            ["net"] = l.NetAmount,
            ["tax"] = l.TaxAmount,
            ["total"] = l.Total,
            ["taxed"] = l.Taxes.Any(t => !t.IsWithholding),
        }).ToList();
        var taxes = document.Taxes.Select(t => (object?)new Dictionary<string, object?>
        {
            ["code"] = t.TaxCode,
            ["rate"] = t.Rate,
            ["base"] = t.TaxBase,
            ["amount"] = t.Amount,
            ["withholding"] = t.IsWithholding,
        }).ToList();
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["document"] = new Dictionary<string, object?>
            {
                ["type"] = document.DocumentType,
                ["number"] = document.NumberText,
                ["date"] = document.DocumentDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["posting_date"] = document.PostingDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["status"] = document.Status,
                ["fiscal_status"] = document.FiscalStatus,
                ["currency"] = document.CurrencyCode,
                ["base_currency"] = document.BaseCurrencyCode,
                ["exchange_rate"] = document.ExchangeRate,
                ["exchange_rate_date"] = document.ExchangeRateDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["reference_currency"] = document.ReferenceCurrencyCode,
                ["reference_rate"] = document.ReferenceRate,
                ["reference_total"] = document.ReferenceTotal,
                ["subtotal"] = document.Subtotal,
                ["discount_total"] = document.DiscountTotal,
                ["net_total"] = document.NetTotal,
                ["tax_total"] = document.TaxTotal,
                ["withholding_total"] = document.WithholdingTotal,
                ["rounding_adjustment"] = document.RoundingAdjustment,
                ["total"] = document.Total,
                ["payable_total"] = document.PayableTotal,
                ["base_total"] = document.BaseTotal,
                ["notes"] = document.Notes,
                ["decimals"] = decimals,
            },
            ["lines"] = lines,
            ["taxes"] = taxes,
        };
    }
}
