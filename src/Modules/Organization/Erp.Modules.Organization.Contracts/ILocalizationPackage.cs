using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Contracts;

/// <summary>
/// Paquete de país instalado (<c>src/Localization</c>). Se registra en DI con este tipo; cada empresa guarda cuál usa y en
/// qué versión.
/// </summary>
public interface ILocalizationPackage
{
    /// <summary>Código estable.</summary>
    string Code { get; }

    string Version { get; }

    /// <summary>País de las empresas que pueden usarlo (ISO 3166-1, dos letras).</summary>
    string Country { get; }

    /// <summary>Comprueba la identificación fiscal y los campos propios del país, estos con el JSON Schema del paquete.</summary>
    Result Validate(CompanyFiscalData data);
}

/// <summary>Datos fiscales de una empresa, cuyo significado solo conoce el paquete de país.</summary>
/// <param name="TaxIdType">Tipo de identificación.</param>
/// <param name="TaxId">Número.</param>
/// <param name="TaxIdCheckDigit">Dígito de verificación, donde exista.</param>
/// <param name="Ext">Objeto JSON con los campos del país.</param>
public sealed record CompanyFiscalData(string? TaxIdType, string? TaxId, string? TaxIdCheckDigit, string Ext);
