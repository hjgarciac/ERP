using Erp.SharedKernel.Results;

namespace Erp.Rules;

/// <summary>Errores del motor. Sus códigos son contrato público; <c>path</c> dice dónde está el problema.</summary>
public static class RuleErrors
{
    public static readonly Error AttributeNotRegistered =
        Error.Validation("rules.attribute.not_registered", "El atributo no está registrado para este tipo de reglas.");

    public static readonly Error OutcomeFieldNotRegistered =
        Error.Validation("rules.outcome.not_registered", "El campo del resultado no está registrado para este tipo de reglas.");

    public static readonly Error OutcomeFieldRequired =
        Error.Validation("rules.outcome.required", "Falta un campo obligatorio del resultado.");

    public static readonly Error ValueInvalid =
        Error.Validation("rules.value.invalid", "El valor no es del tipo que espera el campo.");

    public static readonly Error ConditionMalformed =
        Error.Validation("rules.condition.malformed", "La condición no tiene la forma esperada.");

    public static readonly Error OperatorUnknown =
        Error.Validation("rules.condition.operator_unknown", "El operador no existe.");

    public static readonly Error OperatorNotAllowed =
        Error.Validation("rules.condition.operator_not_allowed", "El operador no se puede usar con este tipo de atributo.");

    public static readonly Error RangeInverted =
        Error.Validation("rules.condition.range_inverted", "El inicio del rango es mayor que el final.");

    public static readonly Error ConditionTooComplex =
        Error.Validation("rules.condition.too_complex", "La condición tiene demasiados niveles o elementos.");

    public static readonly Error RuleCodeInvalid =
        Error.Validation("rules.rule.code_invalid", "El código de la regla está vacío o repetido.");

    public static readonly Error ValidityInverted =
        Error.Validation("rules.rule.validity_inverted", "La regla termina antes de empezar.");

    public static readonly Error ValueUnitUnknown =
        Error.Validation("rules.value_unit.unknown", "La unidad de valor no existe.");

    public static readonly Error ValueUnitInvalid =
        Error.Validation("rules.value_unit.invalid", "El valor o el periodo de la unidad no es válido.");

    public static readonly Error ValueUnitOverlap =
        Error.Validation("rules.value_unit.overlap", "La unidad tiene dos valores para la misma fecha.");

    /// <summary>No es «no se cumple»: sin el valor de la unidad no se puede saber si la regla aplica.</summary>
    public static readonly Error ValueUnitNotAvailable =
        new("rules.value_unit.not_available", "La unidad de valor no tiene un valor para la fecha indicada.");

    /// <summary>La unidad está ligada a una tasa y quien evalúa no dio su valor para esa fecha.</summary>
    public static readonly Error ValueUnitRateMissing =
        new("rules.value_unit.rate_missing", "Falta la tasa de cambio con la que se valora la unidad.");

    /// <summary>Solo lo admiten los tipos de reglas cuyo documento guarda el valor usado: si no, no se podría recalcular igual.</summary>
    public static readonly Error ValueUnitRateNotSupported =
        Error.Validation("rules.value_unit.rate_not_supported", "Este tipo de reglas no admite unidades ligadas a una tasa de cambio.");
}
