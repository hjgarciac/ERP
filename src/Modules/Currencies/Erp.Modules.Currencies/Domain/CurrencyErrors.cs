using Erp.SharedKernel.Results;

namespace Erp.Modules.Currencies.Domain;

/// <summary>Errores del módulo; sus códigos son contrato público.</summary>
public static class CurrencyErrors
{
    public static readonly Error NotFound = Error.NotFound("currencies.currency.not_found", "La moneda no existe en ISO 4217.");

    public static readonly Error DecimalPlacesInvalid = Error.Validation(
        "currencies.currency.decimal_places_invalid", "Los decimales no pueden ser negativos ni más que los de la moneda.");

    /// <summary>El plan solo permite una moneda.</summary>
    public static readonly Error MultiCurrencyRequired = new(
        "currencies.currency.multi_currency_required", "El plan contratado solo permite una moneda habilitada.", ErrorType.Forbidden);

    public static readonly Error NotEnabled = Error.Validation(
        "currencies.currency.not_enabled", "La moneda no está habilitada.");

    public static readonly Error RateTypeInvalid = Error.Validation(
        "currencies.rate_type.invalid", "El tipo de tasa necesita un código (a-z, 0-9, _) y un nombre.");

    public static readonly Error RateTypeNotFound = Error.NotFound("currencies.rate_type.not_found", "El tipo de tasa no existe.");

    public static readonly Error ProviderNotFound = Error.NotFound(
        "currencies.provider.not_found", "El proveedor de tasas no está disponible.");

    public static readonly Error RateNotFound = Error.NotFound("currencies.rate.not_found", "La tasa no existe.");

    public static readonly Error SameCurrency = Error.Validation(
        "currencies.rate.same_currency", "Las dos monedas de una tasa deben ser distintas.");

    public static readonly Error RateInvalid = Error.Validation(
        "currencies.rate.invalid", "La tasa debe ser mayor que cero, con un máximo de 14 enteros y 10 decimales.");

    public static readonly Error TimeInvalid = Error.Validation(
        "currencies.rate.time_invalid", "La hora de la tasa no admite fracciones de segundo.");

    public static readonly Error ReasonRequired = Error.Validation(
        "currencies.rate.reason_required", "Indique el motivo (máximo 500 caracteres).");

    public static readonly Error RateExists = Error.Conflict(
        "currencies.rate.already_exists", "Ya hay una tasa para esas monedas, tipo, fecha y hora. Corríjala.");

    public static readonly Error OppositeExists = Error.Conflict(
        "currencies.rate.opposite_exists", "Este tipo ya tiene tasas en el sentido contrario: registre la tasa en ese sentido.");

    /// <summary>La corrigieron o anularon después de leerla.</summary>
    public static readonly Error NotCurrent = Error.Conflict(
        "currencies.rate.not_current", "La tasa ya se corrigió o anuló. Vuelva a cargarla.");

    public static readonly Error NotAvailable = new(
        "currencies.rate.not_available", "No hay ninguna tasa para esas monedas hasta esa fecha y hora.");

    public static readonly Error OutOfRange = new(
        "currencies.conversion.out_of_range", "El importe convertido es demasiado grande.");
}
