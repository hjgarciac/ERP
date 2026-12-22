using Erp.Localization.Abstractions.Companies;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Domain;

/// <summary>Datos editables de una empresa.</summary>
/// <param name="LocalizationPackage">Código del paquete de país; <c>null</c> = ninguno.</param>
/// <param name="LocalizationVersion">Versión del paquete; va siempre con su código.</param>
/// <param name="Ext">Objeto JSON con los campos del país.</param>
internal sealed record CompanyDetails(
    string? LegalName,
    string? CountryCode,
    string? BaseCurrency,
    string? TaxIdType,
    string? TaxId,
    string? TaxIdCheckDigit,
    string? LocalizationPackage,
    string? LocalizationVersion,
    string Ext,
    bool IsActive);

/// <summary>Empresa (persona jurídica) del tenant. Se desactiva, no se borra.</summary>
public sealed class Company : TenantOwnedEntity<Guid>
{
    public const int LegalNameMaxLength = 200;
    public const int TaxIdTypeMaxLength = 20;
    public const int TaxIdMaxLength = 50;
    public const int CheckDigitMaxLength = 5;
    public const int PackageMaxLength = 50;
    public const int VersionMaxLength = 30;
    public const string EmptyExt = "{}";

    private Company(Guid id)
        : base(id)
    {
    }

    public string LegalName { get; private set; } = string.Empty;

    /// <summary>ISO 3166-1, dos letras.</summary>
    public string CountryCode { get; private set; } = string.Empty;

    /// <summary>ISO 4217.</summary>
    public string BaseCurrency { get; private set; } = string.Empty;

    /// <summary>Tipo de identificación; sus valores los define cada paquete de país.</summary>
    public string? TaxIdType { get; private set; }

    public string? TaxId { get; private set; }

    public string? TaxIdCheckDigit { get; private set; }

    public string? LocalizationPackage { get; private set; }

    /// <summary>La que se eligió al guardar: actualizar el paquete instalado no cambia las empresas.</summary>
    public string? LocalizationVersion { get; private set; }

    /// <summary>Campos del país, comprobados por su paquete.</summary>
    public string Ext { get; private set; } = EmptyExt;

    public bool IsActive { get; private set; }

    internal static Result<Company> Create(CompanyDetails details, IReadOnlyCollection<IInstalledPackage> packages)
    {
        var company = new Company(Guid.CreateVersion7());
        var changed = company.Change(details, packages, hasIssuedDocuments: false);
        return changed.IsSuccess ? Result.Success(company) : Result.Failure<Company>(changed.Error);
    }

    internal Result Change(CompanyDetails details, IReadOnlyCollection<IInstalledPackage> packages, bool hasIssuedDocuments)
    {
        if (StructureRules.NormalizeName(details.LegalName, LegalNameMaxLength) is not { } legalName)
        {
            return Result.Failure(OrganizationErrors.LegalNameRequired);
        }

        if (!IsoCountries.Exists(details.CountryCode) && packages.All(p => p.Country != details.CountryCode))
        {
            return Result.Failure(OrganizationErrors.CountryInvalid);
        }

        if (hasIssuedDocuments && (details.CountryCode != CountryCode || details.BaseCurrency != BaseCurrency))
        {
            return Result.Failure(OrganizationErrors.CompanyInUse);
        }

        var fiscal = new CompanyFiscalData(
            StructureRules.EmptyToNull(details.TaxIdType),
            StructureRules.EmptyToNull(details.TaxId)?.ToUpperInvariant(),
            StructureRules.EmptyToNull(details.TaxIdCheckDigit),
            details.Ext);
        if (!HasValidTaxId(fiscal))
        {
            return Result.Failure(OrganizationErrors.TaxIdInvalid);
        }

        var package = StructureRules.EmptyToNull(details.LocalizationPackage);
        var version = StructureRules.EmptyToNull(details.LocalizationVersion);
        var localized = CheckLocalization(package, version, details.CountryCode!, fiscal, packages);
        if (localized.IsFailure)
        {
            return localized;
        }

        fiscal = localized.Value;
        if (!HasValidTaxId(fiscal))
        {
            return Result.Failure(OrganizationErrors.TaxIdInvalid);
        }

        (LegalName, CountryCode, BaseCurrency, IsActive) = (legalName, details.CountryCode!, details.BaseCurrency!, details.IsActive);
        (TaxIdType, TaxId, TaxIdCheckDigit) = (fiscal.TaxIdType, fiscal.TaxId, fiscal.TaxIdCheckDigit);
        (LocalizationPackage, LocalizationVersion, Ext) = (package, version, fiscal.Ext);
        return Result.Success();
    }

    /// <summary>Tipo y número van juntos, y el dígito solo con ellos.</summary>
    private static bool HasValidTaxId(CompanyFiscalData fiscal) =>
        (fiscal.TaxIdType is null) == (fiscal.TaxId is null) &&
        (fiscal.TaxIdCheckDigit is null || fiscal.TaxId is not null) &&
        fiscal.TaxIdType is null or { Length: <= TaxIdTypeMaxLength } &&
        fiscal.TaxId is null or { Length: <= TaxIdMaxLength } &&
        fiscal.TaxIdCheckDigit is null or { Length: <= CheckDigitMaxLength };

    private Result<CompanyFiscalData> CheckLocalization(
        string? package, string? version, string country, CompanyFiscalData fiscal, IReadOnlyCollection<IInstalledPackage> packages)
    {
        if (package is null)
        {
            return version is not null ? Result.Failure<CompanyFiscalData>(OrganizationErrors.LocalizationInvalid)
                : fiscal.Ext != EmptyExt ? Result.Failure<CompanyFiscalData>(OrganizationErrors.ExtInvalid)
                : Result.Success(fiscal);
        }

        // La versión que ya tenía se conserva aunque se haya instalado otra: cambiarla es decisión de quien edita.
        if (version is null || packages.FirstOrDefault(p => p.Code == package) is not { } installed || installed.Country != country ||
            (installed.Version != version && (LocalizationPackage != package || LocalizationVersion != version)))
        {
            return Result.Failure<CompanyFiscalData>(OrganizationErrors.LocalizationInvalid);
        }

        return installed.Validate(fiscal, version);
    }
}
