using System.ComponentModel.DataAnnotations;

namespace Erp.Localization.CO.Rates;

/// <summary>
/// Servicio de datos abiertos que publica la tasa representativa del mercado
/// (<c>Localization:Packages:co:ExchangeRates</c>). Si cambia de dirección o de formato se ajusta aquí, sin publicar otra versión.
/// </summary>
public sealed class OpenDataRateOptions : IValidatableObject
{
    public const string SectionName = "ExchangeRates";

    /// <summary>
    /// Consulta completa. <c>{from}</c> y <c>{to}</c> se cambian por los días pedidos (<c>yyyy-MM-dd</c>). Solo HTTPS: de aquí
    /// sale la tasa con la que se factura.
    /// </summary>
    // TODO-LEGAL: confirmar que este conjunto de datos es la fuente oficial que se debe usar y que su dirección es estable.
    [Required]
    public string Url { get; set; } =
        "https://www.datos.gov.co/resource/32sa-8pi3.json" +
        "?$where=vigenciahasta%20%3E%3D%20%27{from}%27%20AND%20vigenciadesde%20%3C%3D%20%27{to}%27&$limit=1000";

    // TODO-LEGAL: confirmar los nombres y el significado de los campos con la documentación del servicio.

    /// <summary>Campo con el valor de la tasa.</summary>
    [Required]
    public string RateField { get; set; } = "valor";

    /// <summary>Campo con el primer día en que rige.</summary>
    [Required]
    public string ValidFromField { get; set; } = "vigenciadesde";

    /// <summary>Campo con el último día en que rige, incluido.</summary>
    [Required]
    public string ValidToField { get; set; } = "vigenciahasta";

    /// <summary>Campo con la moneda del valor; vacío = no se comprueba.</summary>
    public string? CurrencyField { get; set; } = "unidad";

    /// <summary>Formato .NET de las fechas.</summary>
    [Required]
    public string DateFormat { get; set; } = "yyyy-MM-dd'T'HH:mm:ss.fff";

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
