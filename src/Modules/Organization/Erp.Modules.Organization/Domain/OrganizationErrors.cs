using Erp.Modules.Organization.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Domain;

/// <summary>Errores del módulo, además de <see cref="NumberingErrors"/>; sus códigos son contrato público.</summary>
public static class OrganizationErrors
{
    public static readonly Error CompanyNotFound = Error.NotFound("organization.company.not_found", "La empresa no existe.");

    public static readonly Error LegalNameRequired = Error.Validation(
        "organization.company.legal_name_required", "Escriba la razón social (máximo 200 caracteres).");

    public static readonly Error CountryInvalid = Error.Validation(
        "organization.company.country_invalid", "El país no existe en ISO 3166.");

    public static readonly Error CurrencyNotEnabled = Error.Validation(
        "organization.company.currency_not_enabled", "La moneda base no está habilitada.");

    /// <summary>Ya hay documentos numerados con ese país y esa moneda.</summary>
    public static readonly Error CompanyInUse = Error.Conflict(
        "organization.company.in_use", "La empresa ya emitió documentos: no se puede cambiar su país ni su moneda base.");

    public static readonly Error TaxIdInvalid = Error.Validation(
        "organization.company.tax_id_invalid", "La identificación fiscal necesita tipo y número.");

    public static readonly Error TaxIdTaken = Error.Conflict(
        "organization.company.tax_id_taken", "Ya hay una empresa con esa identificación fiscal en ese país.");

    public static readonly Error LocalizationInvalid = Error.Validation(
        "organization.company.localization_invalid", "El paquete de localización no está instalado en esa versión o es de otro país.");

    /// <summary>Sin paquete no hay esquema con el que comprobar los campos del país.</summary>
    public static readonly Error FiscalAttributeInvalid = Error.Validation(
        "organization.company.fiscal_attribute_invalid", "Un campo del país falta, no existe o tiene un valor que el paquete no admite.");

    public static readonly Error ExtInvalid = Error.Validation(
        "organization.company.ext_invalid", "Los campos del país solo se admiten con un paquete de localización.");

    public static readonly Error CompanyLimitReached = new(
        "organization.company.limit_reached", "El plan contratado no admite más empresas activas.", ErrorType.Forbidden);

    public static readonly Error BranchNotFound = NumberingErrors.BranchNotFound;

    public static readonly Error MunicipalityTooLong = Error.Validation(
        "organization.branch.municipality_too_long", "El código del municipio admite hasta 20 caracteres.");

    public static readonly Error AddressTooLong = Error.Validation(
        "organization.branch.address_too_long", "La dirección admite hasta 300 caracteres.");

    public static readonly Error TimeZoneInvalid = Error.Validation(
        "organization.branch.time_zone_invalid", "La zona horaria debe ser un nombre IANA, como America/New_York.");

    public static readonly Error BranchLimitReached = new(
        "organization.branch.limit_reached", "El plan contratado no admite más sucursales activas.", ErrorType.Forbidden);

    public static readonly Error WarehouseNotFound = Error.NotFound("organization.warehouse.not_found", "El almacén no existe.");

    public static readonly Error MultiWarehouseRequired = new(
        "organization.warehouse.multi_warehouse_required", "El plan contratado solo permite un almacén activo.", ErrorType.Forbidden);

    public static readonly Error LocationNotFound = Error.NotFound("organization.location.not_found", "La ubicación no existe.");

    public static readonly Error ParentLocationInvalid = Error.Validation(
        "organization.location.parent_invalid", "La ubicación superior debe ser otra del mismo almacén.");

    /// <summary>Quedaría dentro de sí misma.</summary>
    public static readonly Error LocationCycle = Error.Validation(
        "organization.location.cycle", "Una ubicación no puede quedar dentro de sí misma ni de una que contiene.");

    public static readonly Error CodeInvalid = Error.Validation(
        "organization.structure.code_invalid", "El código admite hasta 20 letras, números, puntos y guiones, y empieza por letra o número.");

    public static readonly Error NameRequired = Error.Validation(
        "organization.structure.name_required", "Escriba el nombre (máximo 100 caracteres).");

    public static readonly Error CodeTaken = Error.Conflict(
        "organization.structure.code_taken", "Ya hay otro registro con ese código.");

    public static readonly Error ParentInactive = Error.Conflict(
        "organization.structure.parent_inactive", "La empresa, sucursal o almacén al que pertenece está inactivo.");

    /// <summary>De ella dependen sucursales, almacenes o series activos.</summary>
    public static readonly Error HasActiveChildren = Error.Conflict(
        "organization.structure.has_active_children", "Desactive primero lo que depende de este registro.");

    public static readonly Error PrefixInvalid = Error.Validation(
        "organization.numbering.prefix_invalid", "El prefijo admite hasta 20 letras, números, puntos, barras y guiones.");

    public static readonly Error NumberFormatInvalid = Error.Validation(
        "organization.numbering.number_format_invalid", "El número admite entre 1 y 15 cifras, y el periodo puede ser el año o el año y el mes.");

    public static readonly Error NumberDigitsTooFew = Error.Validation(
        "organization.numbering.number_digits_too_few", "El último número del rango tiene más cifras de las que admite el formato.");

    public static readonly Error RangeInvalid = Error.Validation(
        "organization.numbering.range_invalid", "El rango debe empezar en 1 o más y terminar en el mismo número o después.");

    public static readonly Error NextNumberInvalid = Error.Validation(
        "organization.numbering.next_number_invalid", "El siguiente número debe estar dentro del rango.");

    public static readonly Error ValidityInvalid = Error.Validation(
        "organization.numbering.validity_invalid", "La vigencia no puede terminar antes de empezar.");

    public static readonly Error AlertInvalid = Error.Validation(
        "organization.numbering.alert_invalid", "Avise entre el 1 y el 100 % del rango y con un máximo de 365 días.");

    /// <summary>Ya numeró documentos: solo cambian el final del rango, el de la vigencia, los avisos y el estado.</summary>
    public static readonly Error SeriesInUse = Error.Conflict(
        "organization.numbering.in_use", "La serie ya numeró documentos: solo se puede cambiar hasta cuándo sirve, sus avisos y su estado.");

    public static readonly Error RangeOverlap = Error.Conflict(
        "organization.numbering.range_overlap", "Otra serie de la empresa usa números de ese rango con el mismo prefijo y tipo de documento.");
}
