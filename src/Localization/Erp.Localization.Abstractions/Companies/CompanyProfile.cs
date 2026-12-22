using Erp.Localization.Abstractions.Packages;
using Erp.SharedKernel.Results;

namespace Erp.Localization.Abstractions.Companies;

/// <summary>Paquete de país que una empresa tiene activo y en qué versión de sus datos.</summary>
public sealed record ActivePackage(string Code, SemanticVersion Version);

/// <summary>Datos fiscales de una empresa, cuyo significado solo conoce el paquete de país.</summary>
/// <param name="TaxIdType">Tipo de identificación.</param>
/// <param name="TaxId">Número.</param>
/// <param name="TaxIdCheckDigit">Dígito de verificación, donde exista.</param>
/// <param name="Ext">Objeto JSON con los campos del país.</param>
public sealed record CompanyFiscalData(string? TaxIdType, string? TaxId, string? TaxIdCheckDigit, string Ext);

/// <summary>Lo que las extensiones necesitan saber de una empresa.</summary>
/// <param name="Country">ISO 3166-1, dos letras.</param>
/// <param name="BaseCurrency">ISO 4217.</param>
/// <param name="Package"><c>null</c> si no tiene ninguno.</param>
public sealed record CompanyProfile(
    Guid Id, string LegalName, string Country, string BaseCurrency, CompanyFiscalData Fiscal, ActivePackage? Package);

/// <summary>Empresas del tenant actual. Lo implementa el módulo de organización; no comprueba permisos.</summary>
public interface ICompanyProfiles
{
    Task<CompanyProfile?> FindAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>Todas, también las inactivas: siguen teniendo documentos.</summary>
    Task<IReadOnlyList<CompanyProfile>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>Errores del mecanismo de paquetes; sus códigos son contrato público.</summary>
public static class LocalizationErrors
{
    public static readonly Error PackageNotInstalled = Error.Conflict(
        "localization.package_not_installed", "El paquete de localización de la empresa no está instalado.");

    /// <summary>El paquete trae reglas de impuestos pero aún no se han publicado en el tenant.</summary>
    public static readonly Error RulesNotReady = Error.Conflict(
        "localization.rules_not_ready", "Las reglas de impuestos del paquete de localización aún no están publicadas.");

    /// <summary>El documento ya pasó por el organismo fiscal: se corrige con una nota.</summary>
    public static readonly Error CreditNoteRequired = Error.Conflict(
        "localization.credit_note_required", "El documento ya no se puede anular: se corrige con una nota crédito.");
}
