using System.Text.Json.Serialization;
using Erp.Modules.Parties.Application;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;
using Erp.Modules.Parties.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Parties.Endpoints;

/// <summary>Listas para los formularios, ya traducidas.</summary>
/// <param name="PerCompany">Cada empresa lleva sus terceros: al crear uno hay que indicar la suya.</param>
/// <param name="PriceLists">Las que se pueden asignar a un cliente.</param>
/// <param name="TaxAttributes">Los que definen los paquetes de localización instalados.</param>
public sealed record PartyOptionsResponse(
    bool PerCompany,
    IReadOnlyList<PartyIdTypeResponse> IdTypes,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Currencies,
    IReadOnlyList<PriceListResponse> PriceLists,
    IReadOnlyList<TaxAttributeDefinitionResponse> TaxAttributes);

/// <summary>Tipo de identificación que se puede elegir.</summary>
/// <param name="Country">ISO 3166-1; <c>null</c> = sirve para cualquier país.</param>
/// <param name="Kinds">Quién puede tenerlo: <c>person</c>, <c>organization</c>.</param>
/// <param name="Help">Cómo se escribe el número, en el idioma de quien pregunta; <c>null</c> si el tipo no lo dice.</param>
public sealed record PartyIdTypeResponse(
    string Code, string Name, string? Country, IReadOnlyList<string> Kinds, bool HasCheckDigit, bool DigitsOnly, string? Help);

public sealed record PriceListResponse(Guid Id, string Name);

/// <summary>Atributo fiscal que se puede registrar.</summary>
/// <param name="Multiple">Puede tener varios valores a la vez.</param>
/// <param name="Options">Valores admitidos; vacío = texto libre.</param>
public sealed record TaxAttributeDefinitionResponse(string Key, string Name, bool Multiple, IReadOnlyList<TaxAttributeOptionResponse> Options);

public sealed record TaxAttributeOptionResponse(string Value, string Name);

/// <summary>Tercero en la lista.</summary>
/// <param name="CompanyId"><c>null</c> = común a todas las empresas.</param>
/// <param name="Roles">Los activos.</param>
public sealed record PartyListItemResponse(
    Guid Id,
    Guid? CompanyId,
    string Kind,
    string IdType,
    string IdNumber,
    string? IdCheckDigit,
    string DisplayName,
    string? TradeName,
    bool IsActive,
    IReadOnlyList<string> Roles)
{
    internal static PartyListItemResponse From(PartyListItem item) => new(
        item.Party.Id, item.Party.CompanyId, PartyNames.Of(item.Party.Kind), item.Party.IdType, item.Party.IdNumber, item.Party.IdCheckDigit,
        item.Party.DisplayName, item.Party.TradeName, item.Party.IsActive, item.Roles);
}

/// <summary>Datos generales de un tercero.</summary>
/// <param name="Kind"><c>person</c> o <c>organization</c>.</param>
/// <param name="DisplayName">Razón social, o nombres y apellidos.</param>
/// <param name="RowVersion">Se devuelve al guardar, para detectar cambios simultáneos.</param>
public sealed record PartyResponse(
    Guid Id,
    Guid? CompanyId,
    string Kind,
    string IdType,
    string IdNumber,
    string? IdCheckDigit,
    string? FirstName,
    string? MiddleName,
    string? LastName,
    string? SecondLastName,
    string? LegalName,
    string? TradeName,
    string DisplayName,
    bool IsActive,
    uint RowVersion)
{
    internal static PartyResponse From(Party party, uint rowVersion) => new(
        party.Id, party.CompanyId, PartyNames.Of(party.Kind), party.IdType, party.IdNumber, party.IdCheckDigit, party.FirstName,
        party.MiddleName, party.LastName, party.SecondLastName, party.LegalName, party.TradeName, party.DisplayName, party.IsActive, rowVersion);
}

/// <summary>Ficha de un tercero. Los atributos fiscales se piden aparte.</summary>
public sealed record PartyDetailResponse(
    PartyResponse Party,
    IReadOnlyList<PartyRoleResponse> Roles,
    IReadOnlyList<PartyContactResponse> Contacts,
    IReadOnlyList<PartyAddressResponse> Addresses);

/// <summary>Rol de un tercero y sus condiciones. Los importes van como texto: un número JSON pierde decimales en el navegador.</summary>
/// <param name="PaymentTermDays">0 = contado.</param>
/// <param name="CreditLimit"><c>null</c> = sin límite definido.</param>
/// <param name="CreditUsed">Saldo pendiente en la moneda del límite; <c>null</c> si no hay límite.</param>
/// <param name="CreditAvailable">Negativo si debe más que el límite.</param>
public sealed record PartyRoleResponse(
    string Role,
    bool IsActive,
    int? PaymentTermDays,
    Guid? PriceListId,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal? CreditLimit,
    string? CreditCurrency,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal? CreditUsed,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal? CreditAvailable,
    Guid? SalespersonId,
    string? SalespersonName,
    uint RowVersion)
{
    internal static PartyRoleResponse From(PartyRole role, PartyCredit? credit, string? salesperson, uint rowVersion) => new(
        role.Role, role.IsActive, role.PaymentTermDays, role.PriceListId, role.CreditLimit, role.CreditCurrency, credit?.Used,
        credit?.Available, role.SalespersonId, salesperson, rowVersion);
}

public sealed record PartyContactResponse(
    Guid Id, string Name, string? Position, string? Email, string? Phone, bool IsPrimary, bool IsActive, uint RowVersion)
{
    internal static PartyContactResponse From(PartyContact contact, uint rowVersion) => new(
        contact.Id, contact.Name, contact.Position, contact.Email, contact.Phone, contact.IsPrimary, contact.IsActive, rowVersion);
}

/// <summary>Dirección de un tercero.</summary>
/// <param name="MunicipalityName"><c>null</c> si el país no tiene catálogo instalado.</param>
public sealed record PartyAddressResponse(
    Guid Id,
    string Name,
    string Line,
    string CountryCode,
    string? MunicipalityCode,
    string? MunicipalityName,
    string? PostalCode,
    bool IsPrimary,
    bool IsActive,
    uint RowVersion)
{
    internal static PartyAddressResponse From(PartyAddress address, IEnumerable<IMunicipalityDirectory> municipalities, uint rowVersion) => new(
        address.Id, address.Name, address.Line, address.CountryCode, address.MunicipalityCode,
        address.MunicipalityCode is { } code ? municipalities.FirstOrDefault(m => m.Country == address.CountryCode)?.FindName(code) : null,
        address.PostalCode, address.IsPrimary, address.IsActive, rowVersion);
}

public sealed record PartyTaxAttributesResponse(IReadOnlyList<PartyTaxAttributeResponse> Items);

/// <summary>Valor de un atributo fiscal durante unas fechas.</summary>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
/// <param name="IsVoided">Se registró por error: no rige en ninguna fecha.</param>
public sealed record PartyTaxAttributeResponse(
    Guid Id, string Key, string Value, DateOnly ValidFrom, DateOnly? ValidTo, bool IsVoided, uint RowVersion)
{
    internal static PartyTaxAttributeResponse From(PartyTaxEntry attribute, uint rowVersion) => new(
        attribute.Id, attribute.Key, attribute.Value, attribute.ValidFrom, attribute.ValidTo, attribute.IsVoided, rowVersion);
}

/// <summary>Tercero nuevo.</summary>
/// <param name="CompanyId">Solo si cada empresa lleva sus terceros.</param>
public sealed record CreatePartyRequest(
    Guid? CompanyId,
    string? Kind,
    string? IdType,
    string? IdNumber,
    string? IdCheckDigit,
    string? FirstName,
    string? MiddleName,
    string? LastName,
    string? SecondLastName,
    string? LegalName,
    string? TradeName,
    bool? IsActive)
{
    internal PartyInput ToInput() => new(
        PartyNames.ReadKind(Kind!), IdType, IdNumber, IdCheckDigit, FirstName, MiddleName, LastName, SecondLastName, LegalName, TradeName,
        IsActive!.Value);
}

public sealed record UpdatePartyRequest(
    string? Kind,
    string? IdType,
    string? IdNumber,
    string? IdCheckDigit,
    string? FirstName,
    string? MiddleName,
    string? LastName,
    string? SecondLastName,
    string? LegalName,
    string? TradeName,
    bool? IsActive,
    uint? RowVersion)
{
    internal PartyInput ToInput() => new(
        PartyNames.ReadKind(Kind!), IdType, IdNumber, IdCheckDigit, FirstName, MiddleName, LastName, SecondLastName, LegalName, TradeName,
        IsActive!.Value);
}

/// <summary>Condiciones de un rol.</summary>
/// <param name="RowVersion"><c>null</c> = el tercero aún no tenía ese rol.</param>
public sealed record SavePartyRoleRequest(
    bool? IsActive,
    int? PaymentTermDays,
    Guid? PriceListId,
    decimal? CreditLimit,
    string? CreditCurrency,
    Guid? SalespersonId,
    uint? RowVersion)
{
    internal PartyRoleData ToData() => new(IsActive!.Value, PaymentTermDays, PriceListId, CreditLimit, CreditCurrency, SalespersonId);
}

/// <summary>Cómo queda un contacto.</summary>
/// <param name="RowVersion"><c>null</c> solo al crearlo.</param>
public sealed record SavePartyContactRequest(
    string? Name, string? Position, string? Email, string? Phone, bool? IsPrimary, bool? IsActive, uint? RowVersion)
{
    internal PartyContactData ToData() => new(Name, Position, Email, Phone, IsPrimary!.Value, IsActive!.Value);
}

/// <summary>Cómo queda una dirección.</summary>
/// <param name="RowVersion"><c>null</c> solo al crearla.</param>
public sealed record SavePartyAddressRequest(
    string? Name,
    string? Line,
    string? CountryCode,
    string? MunicipalityCode,
    string? PostalCode,
    bool? IsPrimary,
    bool? IsActive,
    uint? RowVersion)
{
    internal PartyAddressData ToData() => new(Name, Line, CountryCode, MunicipalityCode, PostalCode, IsPrimary!.Value, IsActive!.Value);
}

/// <summary>Valor nuevo. Si el anterior no tenía fin, termina el día antes.</summary>
public sealed record RegisterTaxAttributeRequest(string? Key, string? Value, DateOnly? ValidFrom, DateOnly? ValidTo);

/// <summary>Cambio de fin de un valor.</summary>
/// <param name="ValidTo"><c>null</c> = vuelve a no tener fin.</param>
public sealed record EndTaxAttributeRequest(DateOnly? ValidTo, uint? RowVersion);

internal sealed class CreatePartyRequestValidator : AbstractValidator<CreatePartyRequest>
{
    public CreatePartyRequestValidator()
    {
        RuleFor(r => r.Kind).NotEmpty().Must(k => string.IsNullOrEmpty(k) || PartyNames.ToKind(k) is not null);
        RuleFor(r => r.IdType).NotEmpty();
        RuleFor(r => r.IdNumber).NotEmpty();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class UpdatePartyRequestValidator : AbstractValidator<UpdatePartyRequest>
{
    public UpdatePartyRequestValidator()
    {
        RuleFor(r => r.Kind).NotEmpty().Must(k => string.IsNullOrEmpty(k) || PartyNames.ToKind(k) is not null);
        RuleFor(r => r.IdType).NotEmpty();
        RuleFor(r => r.IdNumber).NotEmpty();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class SavePartyRoleRequestValidator : AbstractValidator<SavePartyRoleRequest>
{
    public SavePartyRoleRequestValidator() => RuleFor(r => r.IsActive).NotNull();
}

internal sealed class SavePartyContactRequestValidator : AbstractValidator<SavePartyContactRequest>
{
    public SavePartyContactRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(PartyContact.NameMaxLength);
        RuleFor(r => r.Position).MaximumLength(PartyContact.PositionMaxLength);
        RuleFor(r => r.Email).MaximumLength(PartyContact.EmailMaxLength).EmailAddress().When(r => !string.IsNullOrWhiteSpace(r.Email));
        RuleFor(r => r.Phone).MaximumLength(PartyContact.PhoneMaxLength);
        RuleFor(r => r.IsPrimary).NotNull();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class SavePartyAddressRequestValidator : AbstractValidator<SavePartyAddressRequest>
{
    public SavePartyAddressRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(PartyAddress.NameMaxLength);
        RuleFor(r => r.Line).NotEmpty().MaximumLength(PartyAddress.LineMaxLength);
        RuleFor(r => r.CountryCode).NotEmpty();
        RuleFor(r => r.MunicipalityCode).MaximumLength(PartyAddress.MunicipalityMaxLength);
        RuleFor(r => r.PostalCode).MaximumLength(PartyAddress.PostalCodeMaxLength);
        RuleFor(r => r.IsPrimary).NotNull();
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class RegisterTaxAttributeRequestValidator : AbstractValidator<RegisterTaxAttributeRequest>
{
    public RegisterTaxAttributeRequestValidator()
    {
        RuleFor(r => r.Key).NotEmpty();
        RuleFor(r => r.Value).NotEmpty().MaximumLength(PartyTaxEntry.ValueMaxLength);
        RuleFor(r => r.ValidFrom).NotNull();
    }
}

/// <summary>Sin reglas de campo: la versión que falta es un conflicto, como en el resto de la Api.</summary>
internal sealed class EndTaxAttributeRequestValidator : AbstractValidator<EndTaxAttributeRequest>;
