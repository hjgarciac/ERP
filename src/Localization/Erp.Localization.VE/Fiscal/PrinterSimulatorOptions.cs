using System.ComponentModel.DataAnnotations;

namespace Erp.Localization.VE.Fiscal;

/// <summary>Dónde está la imprenta simulada que corre aparte (<c>Localization:Packages:ve:PrinterSimulator</c>).</summary>
public sealed class PrinterSimulatorOptions : IValidatableObject
{
    public const string SectionName = "PrinterSimulator";

    /// <summary>Vacío = no se ofrece. La pone quien instala, nunca una empresa: el worker llama a esta dirección.</summary>
    public string? Url { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrEmpty(Url) &&
            (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            yield return new ValidationResult("La dirección de la imprenta simulada debe ser HTTP o HTTPS.", [nameof(Url)]);
        }
    }
}
