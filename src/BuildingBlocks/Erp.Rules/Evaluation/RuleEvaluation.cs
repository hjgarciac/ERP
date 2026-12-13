namespace Erp.Rules.Evaluation;

/// <summary>Qué dio una condición.</summary>
/// <param name="Path">Dónde está en la condición de la regla (<c>$.conditions[0]</c>).</param>
/// <param name="Operator">Operador, como en el JSON.</param>
/// <param name="Attribute">Atributo comparado, si lo hay.</param>
/// <param name="Passed">Si se cumplió.</param>
/// <param name="Children">Condiciones internas evaluadas; las que no hicieron falta para decidir no aparecen.</param>
public sealed record ConditionTrace(
    string Path, string Operator, string? Attribute, bool Passed, IReadOnlyList<ConditionTrace> Children);

/// <summary>Regla que se aplicó.</summary>
/// <param name="Code">Regla aplicada.</param>
/// <param name="Outcome">Su resultado.</param>
/// <param name="Condition">Por qué se cumplió; <c>null</c> si la regla no tiene condición.</param>
public sealed record AppliedRule(string Code, IReadOnlyDictionary<string, RuleValue> Outcome, ConditionTrace? Condition);

public enum RuleStatus
{
    Applied = 1,
    NotMatched = 2,
    OutOfValidity = 3,

    /// <summary>Una regla excluyente anterior detuvo la evaluación.</summary>
    Excluded = 4,
}

/// <summary>Qué pasó con una regla, se aplicara o no.</summary>
public sealed record RuleTrace(string Code, RuleStatus Status, ConditionTrace? Condition);

/// <summary>Resultado de evaluar un conjunto. Con la misma versión, contexto y fecha es siempre el mismo.</summary>
/// <param name="RuleSetId">Versión usada: el documento la guarda para poder recalcular igual.</param>
/// <param name="RuleSetCode">Conjunto.</param>
/// <param name="RuleSetVersion">Número de versión.</param>
/// <param name="Date">Fecha con la que se eligieron las reglas vigentes.</param>
/// <param name="Applied">Reglas aplicadas, en orden de prioridad.</param>
/// <param name="Trace">Todas las reglas, si se pidió explicar; si no, vacío.</param>
public sealed record RuleEvaluation(
    Guid RuleSetId,
    string RuleSetCode,
    int RuleSetVersion,
    DateOnly Date,
    IReadOnlyList<AppliedRule> Applied,
    IReadOnlyList<RuleTrace> Trace);
