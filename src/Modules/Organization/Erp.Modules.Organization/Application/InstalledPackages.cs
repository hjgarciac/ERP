using System.Text.Json;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Parties;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Platform.Contracts.Tenants;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Application;

/// <summary>Los paquetes instalados con lo que una empresa debe cumplir para activar cada uno.</summary>
internal sealed class InstalledPackages(LocalizationRegistry registry, IEnumerable<IPartyIdValidator> validators)
{
    public IReadOnlyList<InstalledPackage> All { get; } =
        [.. registry.Packages.Select(p => new InstalledPackage(p, [.. validators.Where(v => v.Country == p.Manifest.Country)]))];

    /// <summary>Los de ISO 3166 más los que declaren los paquetes.</summary>
    public IReadOnlyList<string> Countries { get; } =
        [.. IsoCountries.All.Union(registry.Packages.Select(p => p.Manifest.Country), StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}

/// <summary>Los paquetes que el tenant actual puede activar: los que están en vista previa son solo para tenants de prueba.</summary>
internal sealed class AvailablePackages(InstalledPackages installed, IPlatformTenantsApi tenants)
{
    public async Task<IReadOnlyList<InstalledPackage>> ListAsync(CancellationToken cancellationToken) =>
        installed.All.Any(p => p.IsPreview) && await tenants.GetCurrentAsync(cancellationToken) is not { IsTest: true }
            ? [.. installed.All.Where(p => !p.IsPreview)]
            : installed.All;
}

internal sealed class InstalledPackage(LocalizationPackage package, IReadOnlyList<IPartyIdValidator> validators) : IInstalledPackage
{
    public string Code => package.Manifest.Code;

    public string Version => package.Manifest.Version.ToString();

    public string Country => package.Manifest.Country;

    public bool IsPreview => package.Manifest.Preview;

    /// <summary>Tipos de identificación que puede tener una empresa del país.</summary>
    public IReadOnlyList<PartyIdType> TaxIdTypes { get; } =
        [.. validators.SelectMany(v => v.Types).Where(t => t.Kinds.Contains(PartyKind.Organization))];

    /// <summary>Datos fiscales de la empresa en la versión instalada, por código.</summary>
    public IReadOnlyList<FiscalAttributeSeed> CompanyAttributes => CompanyAttributesAt(package.Manifest.Version);

    public Result<CompanyFiscalData> Validate(CompanyFiscalData data, string version)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!SemanticVersion.TryParse(version, out var active))
        {
            return Result.Failure<CompanyFiscalData>(OrganizationErrors.LocalizationInvalid);
        }

        return CheckFields(data.Ext, active) is { } error ? Result.Failure<CompanyFiscalData>(error) : CheckTaxId(data);
    }

    private Result<CompanyFiscalData> CheckTaxId(CompanyFiscalData data)
    {
        if (data.TaxIdType is null || validators.Count == 0)
        {
            return Result.Success(data);
        }

        var type = validators.SelectMany(v => v.Types.Select(t => (Validator: v, Type: t))).FirstOrDefault(t => t.Type.Code == data.TaxIdType);
        if (type.Validator is null || !type.Type.Kinds.Contains(PartyKind.Organization) ||
            (data.TaxIdCheckDigit is not null && !type.Type.HasCheckDigit))
        {
            return Result.Failure<CompanyFiscalData>(OrganizationErrors.TaxIdInvalid);
        }

        var valid = type.Validator.Validate(new PartyIdentification(data.TaxIdType, data.TaxId!, data.TaxIdCheckDigit));
        return valid.IsSuccess
            ? Result.Success(data with { TaxId = valid.Value.Number, TaxIdCheckDigit = valid.Value.CheckDigit })
            : Result.Failure<CompanyFiscalData>(valid.Error);
    }

    /// <summary>Solo los atributos de empresa que declara el paquete, con sus valores admitidos y, si cambian con el tiempo, sus fechas.</summary>
    private Error? CheckFields(string ext, SemanticVersion version)
    {
        var declared = CompanyAttributesAt(version).ToDictionary(a => a.Code, StringComparer.Ordinal);
        using var fields = JsonDocument.Parse(ext);
        foreach (var field in fields.RootElement.EnumerateObject())
        {
            if (!declared.Remove(field.Name, out var attribute) || CompanyAttributePeriod.Read(field.Value, attribute.Multiple) is not { } periods ||
                (attribute.Options is { Count: > 0 } options && periods.Any(p => !options.Contains(p.Value, StringComparer.Ordinal))))
            {
                return OrganizationErrors.FiscalAttributeInvalid.With("attribute", field.Name);
            }
        }

        return declared.Values.FirstOrDefault(a => a.Required) is { } missing
            ? OrganizationErrors.FiscalAttributeInvalid.With("attribute", missing.Code)
            : null;
    }

    private IReadOnlyList<FiscalAttributeSeed> CompanyAttributesAt(SemanticVersion version) =>
        [.. package.DataAt(version).FiscalAttributes.Where(a => a.Scope == FiscalAttributeScope.Company)];
}
