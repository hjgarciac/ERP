using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Erp.BuildingBlocks.Translations;
using Erp.Documents.Model;
using Fluid;
using Fluid.Values;

namespace Erp.Documents.Rendering;

/// <summary>
/// Plantilla de un tipo de documento (Liquid). Un módulo o un paquete de país registra la suya; si ninguna responde se usa la
/// genérica que trae el motor.
/// </summary>
public interface IDocumentTemplateProvider
{
    /// <returns><c>null</c> si no tiene plantilla para ese tipo.</returns>
    Task<string?> FindAsync(Document document, CancellationToken cancellationToken);
}

/// <summary>
/// Datos de otros módulos para la plantilla (nombre de la empresa, del tercero, leyendas del país...). Se agregan al modelo
/// bajo la clave que el proveedor elija.
/// </summary>
public interface IDocumentPrintDataSource
{
    Task AddAsync(Document document, IDictionary<string, object?> model, CancellationToken cancellationToken);
}

/// <summary>Arma el HTML de un documento con su plantilla. Los textos visibles salen de las traducciones (filtro <c>t</c>).</summary>
public sealed class DocumentHtmlRenderer(
    IEnumerable<IDocumentTemplateProvider> templates, IEnumerable<IDocumentPrintDataSource> sources, TranslationCatalog translations)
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
        string? source = null;
        foreach (var provider in templates)
        {
            source = await provider.FindAsync(document, cancellationToken);
            if (source is not null)
            {
                break;
            }
        }

        if (!Parser.TryParse(source ?? Default.Value, out var template, out var error))
        {
            throw new InvalidOperationException($"La plantilla de {document.DocumentType} no es válida: {error}");
        }

        var model = Model(document, decimals);
        foreach (var data in sources)
        {
            await data.AddAsync(document, model, cancellationToken);
        }

        // Los hosts corren en modo de globalización invariante: los separadores salen de las traducciones del idioma.
        var numbers = (NumberFormatInfo)NumberFormatInfo.InvariantInfo.Clone();
        numbers.NumberDecimalSeparator = translations.Find(language, "documents.pdf.decimal_separator") ?? ".";
        numbers.NumberGroupSeparator = translations.Find(language, "documents.pdf.group_separator") ?? ",";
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
            .Build();
        var context = new TemplateContext(model, options);
        return await template.RenderAsync(context, Encoder);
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
