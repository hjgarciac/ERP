using Erp.Rules.Conditions;

namespace Erp.Rules;

/// <summary>Qué pasa con las reglas siguientes cuando esta se cumple.</summary>
public enum RuleCombination
{
    /// <summary>Se aplica y se siguen evaluando las demás.</summary>
    Cumulative = 1,

    /// <summary>Se aplica y se detiene la evaluación. Las acumulativas anteriores se conservan.</summary>
    Exclusive = 2,
}

/// <summary>Regla de un conjunto.</summary>
/// <param name="Code">Código único en el conjunto; desempata entre reglas con la misma prioridad.</param>
/// <param name="Priority">Se evalúan de menor a mayor.</param>
/// <param name="Combination">Acumulativa o excluyente.</param>
/// <param name="ValidFrom">Primer día en que rige.</param>
/// <param name="ValidTo">Último día en que rige, incluido; <c>null</c> = sin fin.</param>
/// <param name="Condition"><c>null</c> = se cumple siempre.</param>
/// <param name="Outcome">Resultado, con los campos de la <see cref="RuleDefinition"/>.</param>
public sealed record Rule(
    string Code,
    int Priority,
    RuleCombination Combination,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    RuleCondition? Condition,
    IReadOnlyDictionary<string, RuleValue> Outcome)
{
    /// <summary>Códigos de las unidades de valor que usan la condición y el resultado; puede repetirlos.</summary>
    public IEnumerable<string> ReferencedUnits(RuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return (Condition?.ReferencedUnits() ?? []).Concat(definition.Outcome
            .Select(f => f.UnitField is { } unit && Outcome.TryGetValue(unit, out var code) ? code.Text : null).OfType<string>());
    }
}

/// <summary>Una versión de un conjunto de reglas con todo lo que necesita para evaluarse.</summary>
/// <param name="Id">Identifica esta versión.</param>
/// <param name="Code">Código del conjunto.</param>
/// <param name="Version">Número de versión; el documento lo guarda.</param>
/// <param name="Definition">Atributos y campos del resultado.</param>
/// <param name="Rules">Reglas, en cualquier orden.</param>
/// <param name="Units">Valores de las unidades que usan las condiciones.</param>
public sealed record RuleSetVersion(
    Guid Id, string Code, int Version, RuleDefinition Definition, IReadOnlyList<Rule> Rules, ValueUnitTable Units);
