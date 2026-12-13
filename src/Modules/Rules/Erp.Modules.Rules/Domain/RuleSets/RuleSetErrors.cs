using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Domain.RuleSets;

/// <summary>Errores de los conjuntos de reglas; los del contenido de una regla están en <c>Erp.Rules.RuleErrors</c>.</summary>
public static class RuleSetErrors
{
    public const int CodeMaxLength = 100;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 500;
    public const int ReasonMaxLength = 500;

    public static readonly Error CodeInvalid =
        Error.Validation("rules.rule_set.code_invalid", "El código solo admite minúsculas, números, guiones y puntos.");

    public static readonly Error NameInvalid = Error.Validation("rules.rule_set.name_invalid", "El nombre está vacío o es demasiado largo.");

    public static readonly Error ReasonInvalid =
        Error.Validation("rules.rule_set.reason_invalid", "Indique el motivo de la publicación.");

    public static readonly Error DescriptionTooLong =
        Error.Validation("rules.rule.description_too_long", "La descripción de la regla es demasiado larga.");

    public static readonly Error NotFound = Error.NotFound("rules.rule_set.not_found", "El conjunto de reglas no existe.");

    /// <summary>Ningún módulo instalado declara ya ese tipo de reglas.</summary>
    public static readonly Error DefinitionNotFound =
        Error.NotFound("rules.definition.not_found", "El tipo de reglas no existe.");

    public static readonly Error TooManyCases =
        Error.Validation("rules.simulation.too_many_cases", "Se simulan como máximo 100 casos a la vez.");

    public static readonly Error RuleNotFound = Error.NotFound("rules.rule.not_found", "La regla no existe.");

    public static readonly Error Immutable =
        Error.Conflict("rules.rule_set.immutable", "Una versión publicada no se puede cambiar; cree un borrador nuevo.");

    public static readonly Error NotPublished =
        Error.Conflict("rules.rule_set.not_published", "El borrador nuevo se crea a partir de una versión publicada.");

    public static readonly Error Empty = new("rules.rule_set.empty", "No se puede publicar un conjunto sin reglas.");

    /// <summary>El código ya se usa, o alguien creó antes el borrador de esa versión.</summary>
    public static readonly Error AlreadyExists =
        Error.Conflict("rules.rule_set.already_exists", "Ya existe un conjunto con ese código o un borrador de esa versión.");
}
