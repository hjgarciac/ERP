using System.ComponentModel.DataAnnotations;

namespace Erp.Localization.VE.Rates;

/// <summary>Página en la que el banco central publica su tipo de cambio de referencia (<c>Localization:Packages:ve:ExchangeRates</c>).</summary>
public sealed class CentralBankRateOptions : IValidatableObject
{
    public const string SectionName = "ExchangeRates";

    /// <summary>Solo HTTPS: de aquí sale la tasa con la que se factura.</summary>
    // TODO-LEGAL: confirmar que esta es la tasa que se debe usar para facturar, para el IGTF y para la unidad tributaria.
    [Required]
    public string Url { get; set; } = "https://www.bcv.org.ve/";

    [Range(1, 300)]
    public int TimeoutSeconds { get; set; } = 30;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            yield return new ValidationResult("La dirección de la fuente de tasas debe ser HTTPS.", [nameof(Url)]);
        }
    }
}
