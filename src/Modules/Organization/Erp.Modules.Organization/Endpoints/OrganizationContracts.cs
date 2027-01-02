using System.Text.Json;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Organization.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Organization.Endpoints;

/// <summary>Empresas, sucursales y almacenes en los que el usuario puede trabajar, activos o no.</summary>
public sealed record OrganizationContextResponse(
    IReadOnlyList<ContextCompanyResponse> Companies,
    IReadOnlyList<ContextBranchResponse> Branches,
    IReadOnlyList<ContextWarehouseResponse> Warehouses)
{
    internal static OrganizationContextResponse From(OrganizationContext context, IReadOnlyCollection<Guid> withCertificates) => new(
        [
            .. context.Companies.Select(c =>
                new ContextCompanyResponse(c.Id, c.LegalName, c.BaseCurrency, c.IsActive, withCertificates.Contains(c.Id))),
        ],
        [.. context.Branches.Select(b => new ContextBranchResponse(b.Id, b.CompanyId, b.Code, b.Name, b.TimeZone, b.IsActive))],
        [.. context.Warehouses.Select(w => new ContextWarehouseResponse(w.Id, w.BranchId, w.Code, w.Name, OrganizationNames.Of(w.Type), w.IsActive))]);
}

/// <summary>Empresa que el usuario puede elegir.</summary>
/// <param name="UsesCertificates">Su país documenta retenciones con comprobantes: las pantallas de compras piden también el número de control.</param>
public sealed record ContextCompanyResponse(Guid Id, string LegalName, string BaseCurrency, bool IsActive, bool UsesCertificates = false);

/// <summary>Sucursal que el usuario puede elegir.</summary>
/// <param name="TimeZone">Nombre IANA: decide la fecha de los documentos de la sucursal.</param>
public sealed record ContextBranchResponse(Guid Id, Guid CompanyId, string Code, string Name, string TimeZone, bool IsActive);

/// <summary>Almacén que el usuario puede elegir.</summary>
/// <param name="Type">normal, transit o virtual: las transferencias en dos pasos necesitan uno de tránsito por empresa.</param>
public sealed record ContextWarehouseResponse(Guid Id, Guid BranchId, string Code, string Name, string Type, bool IsActive);

/// <summary>Listas para los formularios.</summary>
/// <param name="Countries">Códigos ISO 3166-1.</param>
/// <param name="Currencies">Monedas habilitadas.</param>
/// <param name="DocumentTypes">Tipos de documento que se pueden numerar.</param>
/// <param name="LocalizationPackages">Paquetes de país que el tenant puede activar.</param>
public sealed record OrganizationOptionsResponse(
    IReadOnlyList<string> Countries,
    IReadOnlyList<string> Currencies,
    IReadOnlyList<string> DocumentTypes,
    IReadOnlyList<LocalizationPackageResponse> LocalizationPackages);

/// <summary>Paquete de país con lo que pide a la empresa que lo activa.</summary>
/// <param name="TaxIdTypes">Tipos de identificación de una empresa del país; ninguno = texto libre.</param>
/// <param name="CompanyAttributes">Datos fiscales que se guardan en <c>ext</c>, con el código como nombre del campo.</param>
public sealed record LocalizationPackageResponse(
    string Code,
    string Version,
    string Country,
    IReadOnlyList<TaxIdTypeResponse> TaxIdTypes,
    IReadOnlyList<CompanyAttributeResponse> CompanyAttributes)
{
    internal static LocalizationPackageResponse From(InstalledPackage package, Func<string, string> textOf, Func<string, string?> findText) => new(
        package.Code,
        package.Version,
        package.Country,
        [.. package.TaxIdTypes.Select(t => new TaxIdTypeResponse(t.Code, textOf(t.NameKey), findText(t.HelpKey)))],
        [.. package.CompanyAttributes.Select(a => CompanyAttributeResponse.From(a, textOf))]);
}

/// <summary>Tipo de identificación de una empresa.</summary>
/// <param name="Help">Cómo se escribe el número, en el idioma de quien pregunta; <c>null</c> si el paquete no lo dice.</param>
public sealed record TaxIdTypeResponse(string Code, string Name, string? Help);

/// <summary>Código con su nombre en el idioma de quien pregunta.</summary>
public sealed record NamedCodeResponse(string Code, string Name);

/// <summary>Dato fiscal de la empresa.</summary>
/// <param name="Required">Sin él no se activa el paquete.</param>
/// <param name="Multiple">Puede tener varios valores a la vez.</param>
/// <param name="Options">Valores admitidos; ninguno = texto libre.</param>
public sealed record CompanyAttributeResponse(string Code, string Name, bool Required, bool Multiple, IReadOnlyList<NamedCodeResponse> Options)
{
    private const string TextPrefix = "organization.fiscal_attributes.";

    internal static CompanyAttributeResponse From(FiscalAttributeSeed attribute, Func<string, string> textOf) => new(
        attribute.Code,
        textOf(TextPrefix + attribute.Code),
        attribute.Required,
        attribute.Multiple,
        [.. (attribute.Options ?? []).Select(o => new NamedCodeResponse(o, textOf($"{TextPrefix}{attribute.Code}.options.{o}")))]);
}

/// <summary>Empresa.</summary>
/// <param name="TaxIdType">Tipo de identificación fiscal, según el país.</param>
/// <param name="LocalizationPackage">Paquete de país; <c>null</c> = ninguno.</param>
/// <param name="Ext">Campos propios del país.</param>
/// <param name="RowVersion">Se devuelve al guardar, para detectar cambios simultáneos.</param>
public sealed record CompanyResponse(
    Guid Id,
    string LegalName,
    string CountryCode,
    string BaseCurrency,
    string? TaxIdType,
    string? TaxId,
    string? TaxIdCheckDigit,
    string? LocalizationPackage,
    string? LocalizationVersion,
    JsonElement Ext,
    bool IsActive,
    uint RowVersion)
{
    internal static CompanyResponse From(Company company, uint rowVersion) => new(
        company.Id, company.LegalName, company.CountryCode, company.BaseCurrency, company.TaxIdType, company.TaxId, company.TaxIdCheckDigit,
        company.LocalizationPackage, company.LocalizationVersion, JsonElement.Parse(company.Ext), company.IsActive, rowVersion);
}

/// <summary>Cómo queda una empresa.</summary>
/// <param name="Ext">Objeto con los campos del país; <c>null</c> = ninguno.</param>
/// <param name="RowVersion"><c>null</c> solo al crearla.</param>
public sealed record SaveCompanyRequest(
    string? LegalName,
    string? CountryCode,
    string? BaseCurrency,
    string? TaxIdType,
    string? TaxId,
    string? TaxIdCheckDigit,
    string? LocalizationPackage,
    string? LocalizationVersion,
    JsonElement? Ext,
    bool? IsActive,
    uint? RowVersion)
{
    internal CompanyDetails ToDetails() => new(
        LegalName, CountryCode, BaseCurrency, TaxIdType, TaxId, TaxIdCheckDigit, LocalizationPackage, LocalizationVersion,
        Ext is { ValueKind: JsonValueKind.Object } ext ? JsonSerializer.Serialize(ext) : Company.EmptyExt, IsActive!.Value);
}

/// <summary>Sucursal.</summary>
/// <param name="MunicipalityCode">Código oficial de su municipio, para los impuestos locales.</param>
/// <param name="TimeZone">Nombre IANA.</param>
public sealed record BranchResponse(
    Guid Id, Guid CompanyId, string Code, string Name, string? Address, string? MunicipalityCode, string TimeZone, bool IsActive, uint RowVersion)
{
    internal static BranchResponse From(Branch branch, uint rowVersion) => new(
        branch.Id, branch.CompanyId, branch.Code, branch.Name, branch.Address, branch.MunicipalityCode, branch.TimeZone, branch.IsActive, rowVersion);
}

public sealed record CreateBranchRequest(
    Guid? CompanyId, string? Code, string? Name, string? Address, string? MunicipalityCode, string? TimeZone, bool? IsActive);

public sealed record UpdateBranchRequest(
    string? Code, string? Name, string? Address, string? MunicipalityCode, string? TimeZone, bool? IsActive, uint? RowVersion);

/// <summary>Almacén.</summary>
/// <param name="Type"><c>normal</c>, <c>transit</c> o <c>virtual</c>.</param>
/// <param name="AllowsNegativeStock">Si se puede despachar más de lo que hay.</param>
public sealed record WarehouseResponse(
    Guid Id, Guid BranchId, string Code, string Name, string Type, bool AllowsNegativeStock, bool IsActive, uint RowVersion)
{
    internal static WarehouseResponse From(Warehouse warehouse, uint rowVersion) => new(
        warehouse.Id, warehouse.BranchId, warehouse.Code, warehouse.Name, OrganizationNames.Of(warehouse.Type),
        warehouse.AllowsNegativeStock, warehouse.IsActive, rowVersion);
}

public sealed record CreateWarehouseRequest(
    Guid? BranchId, string? Code, string? Name, string? Type, bool? AllowsNegativeStock, bool? IsActive);

public sealed record UpdateWarehouseRequest(
    string? Code, string? Name, string? Type, bool? AllowsNegativeStock, bool? IsActive, uint? RowVersion);

/// <summary>Ubicación dentro de un almacén.</summary>
/// <param name="ParentId">La que la contiene; <c>null</c> = directamente en el almacén.</param>
/// <param name="HasChildren">Contiene otras.</param>
public sealed record LocationResponse(
    Guid Id, Guid WarehouseId, Guid? ParentId, string Code, string Name, bool IsActive, bool HasChildren, uint RowVersion)
{
    internal static LocationResponse From(Location location, bool hasChildren, uint rowVersion) => new(
        location.Id, location.WarehouseId, location.ParentId, location.Code, location.Name, location.IsActive, hasChildren, rowVersion);
}

/// <summary>Ubicación nueva.</summary>
/// <param name="ParentId"><c>null</c> = directamente en el almacén.</param>
public sealed record CreateLocationRequest(Guid? ParentId, string? Code, string? Name, bool? IsActive);

/// <summary>Cómo queda una ubicación.</summary>
/// <param name="ParentId">Cambiarla mueve la ubicación con todo lo que contiene.</param>
public sealed record UpdateLocationRequest(Guid? ParentId, string? Code, string? Name, bool? IsActive, uint? RowVersion);

internal sealed class SaveCompanyRequestValidator : AbstractValidator<SaveCompanyRequest>
{
    public SaveCompanyRequestValidator()
    {
        RuleFor(r => r.LegalName).NotEmpty().MaximumLength(Company.LegalNameMaxLength);
        RuleFor(r => r.CountryCode).NotEmpty();
        RuleFor(r => r.BaseCurrency).NotEmpty();
        RuleFor(r => r.TaxIdType).MaximumLength(Company.TaxIdTypeMaxLength);
        RuleFor(r => r.TaxId).MaximumLength(Company.TaxIdMaxLength);
        RuleFor(r => r.TaxIdCheckDigit).MaximumLength(Company.CheckDigitMaxLength);
        RuleFor(r => r.Ext).Must(e => e is null or { ValueKind: JsonValueKind.Object or JsonValueKind.Null });
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class CreateBranchRequestValidator : AbstractValidator<CreateBranchRequest>
{
    public CreateBranchRequestValidator()
    {
        RuleFor(r => r.CompanyId).NotNull();
        RuleFor(r => r.Code).NotEmpty().MaximumLength(StructureRules.CodeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(StructureRules.NameMaxLength);
        RuleFor(r => r.Address).MaximumLength(Branch.AddressMaxLength);
        RuleFor(r => r.MunicipalityCode).MaximumLength(Branch.MunicipalityCodeMaxLength);
        RuleFor(r => r.TimeZone).NotEmpty();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class UpdateBranchRequestValidator : AbstractValidator<UpdateBranchRequest>
{
    public UpdateBranchRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(StructureRules.CodeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(StructureRules.NameMaxLength);
        RuleFor(r => r.Address).MaximumLength(Branch.AddressMaxLength);
        RuleFor(r => r.MunicipalityCode).MaximumLength(Branch.MunicipalityCodeMaxLength);
        RuleFor(r => r.TimeZone).NotEmpty();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class CreateWarehouseRequestValidator : AbstractValidator<CreateWarehouseRequest>
{
    public CreateWarehouseRequestValidator()
    {
        RuleFor(r => r.BranchId).NotNull();
        RuleFor(r => r.Code).NotEmpty().MaximumLength(StructureRules.CodeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(StructureRules.NameMaxLength);
        RuleFor(r => r.Type).NotEmpty().Must(t => string.IsNullOrEmpty(t) || OrganizationNames.ToWarehouseType(t) is not null);
        RuleFor(r => r.AllowsNegativeStock).NotNull();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class UpdateWarehouseRequestValidator : AbstractValidator<UpdateWarehouseRequest>
{
    public UpdateWarehouseRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(StructureRules.CodeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(StructureRules.NameMaxLength);
        RuleFor(r => r.Type).NotEmpty().Must(t => string.IsNullOrEmpty(t) || OrganizationNames.ToWarehouseType(t) is not null);
        RuleFor(r => r.AllowsNegativeStock).NotNull();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class CreateLocationRequestValidator : AbstractValidator<CreateLocationRequest>
{
    public CreateLocationRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(StructureRules.CodeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(StructureRules.NameMaxLength);
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class UpdateLocationRequestValidator : AbstractValidator<UpdateLocationRequest>
{
    public UpdateLocationRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(StructureRules.CodeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(StructureRules.NameMaxLength);
        RuleFor(r => r.IsActive).NotNull();
    }
}
