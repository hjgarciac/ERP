using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Domain;

/// <summary>Errores del módulo; sus códigos son contrato público.</summary>
public static class PartyErrors
{
    public static readonly Error NotFound = Error.NotFound("parties.party.not_found", "El tercero no existe.");

    public static readonly Error CompanyRequired = Error.Validation(
        "parties.party.company_required", "Indique la empresa del tercero: cada empresa lleva los suyos.");

    public static readonly Error CompanyNotAllowed = Error.Validation(
        "parties.party.company_not_allowed", "Los terceros son comunes a todas las empresas: no indique una.");

    public static readonly Error CompanyNotFound = Error.Validation("parties.party.company_not_found", "La empresa no existe.");

    public static readonly Error NameRequired = Error.Validation(
        "parties.party.name_required", "Escriba el nombre y el apellido, o la razón social.");

    public static readonly Error TextTooLong = Error.Validation("parties.party.text_too_long", "Un texto supera la longitud máxima.");

    public static readonly Error IdTypeInvalid = Error.Validation(
        "parties.identification.type_invalid", "El tipo de identificación no existe o no corresponde a ese tipo de persona.");

    public static readonly Error IdNumberInvalid = Error.Validation(
        "parties.identification.number_invalid", "El número de identificación no es válido.");

    public static readonly Error CheckDigitInvalid = Error.Validation(
        "parties.identification.check_digit_invalid", "El dígito de verificación no es válido.");

    public static readonly Error IdentificationTaken = Error.Conflict(
        "parties.identification.taken", "Ya hay un tercero con ese tipo y número de identificación.");

    public static readonly Error RoleUnknown = Error.Validation("parties.role.unknown", "Ese rol no existe.");

    /// <summary>P. ej. límite de crédito en un transportista.</summary>
    public static readonly Error RoleDataNotAllowed = Error.Validation(
        "parties.role.data_not_allowed", "Ese rol no admite alguno de los datos indicados.");

    public static readonly Error PaymentTermInvalid = Error.Validation(
        "parties.role.payment_term_invalid", "El plazo de pago debe estar entre 0 y 3650 días.");

    public static readonly Error CreditLimitInvalid = Error.Validation(
        "parties.role.credit_limit_invalid", "El límite de crédito necesita un importe desde 0, con hasta 4 decimales, y su moneda.");

    public static readonly Error CurrencyNotEnabled = Error.Validation(
        "parties.role.currency_not_enabled", "La moneda del límite de crédito no está habilitada.");

    public static readonly Error PriceListNotFound = Error.Validation("parties.role.price_list_not_found", "La lista de precios no existe.");

    public static readonly Error SalespersonInvalid = Error.Validation(
        "parties.role.salesperson_invalid", "El vendedor debe ser un tercero activo con el rol de vendedor.");

    public static readonly Error ContactNotFound = Error.NotFound("parties.contact.not_found", "El contacto no existe.");

    public static readonly Error ContactNameRequired = Error.Validation("parties.contact.name_required", "Escriba el nombre del contacto.");

    public static readonly Error AddressNotFound = Error.NotFound("parties.address.not_found", "La dirección no existe.");

    public static readonly Error AddressIncomplete = Error.Validation(
        "parties.address.incomplete", "La dirección necesita nombre, dirección y país.");

    public static readonly Error MunicipalityInvalid = Error.Validation(
        "parties.address.municipality_invalid", "El código de municipio no existe en ese país.");

    public static readonly Error TaxAttributeNotFound = Error.NotFound("parties.tax_attribute.not_found", "El atributo fiscal no existe.");

    public static readonly Error TaxAttributeKeyUnknown = Error.Validation(
        "parties.tax_attribute.key_unknown", "Ningún paquete de localización define ese atributo fiscal.");

    public static readonly Error TaxAttributeValueInvalid = Error.Validation(
        "parties.tax_attribute.value_invalid", "El valor no es válido para ese atributo fiscal.");

    public static readonly Error ValidityInvalid = Error.Validation(
        "parties.tax_attribute.validity_invalid", "La vigencia no puede terminar antes de empezar.");

    public static readonly Error ValidityOverlap = Error.Conflict(
        "parties.tax_attribute.validity_overlap", "Ya hay un valor de ese atributo en parte de esas fechas.");
}
