using Erp.Rules.Conditions;
using Erp.SharedKernel.Results;

namespace Erp.Rules.Evaluation;

/// <summary>
/// Versión de un conjunto lista para evaluar. Inmutable y segura entre hilos: se compila una vez por versión y se comparte.
/// </summary>
public sealed class CompiledRuleSet
{
    private readonly CompiledRule[] _rules;
    private readonly ValueUnitTable _units;

    private CompiledRuleSet(RuleSetVersion source, CompiledRule[] rules)
    {
        Id = source.Id;
        Code = source.Code;
        Version = source.Version;
        Definition = source.Definition;
        _units = source.Units;
        _rules = rules;
    }

    public Guid Id { get; }

    public string Code { get; }

    public int Version { get; }

    public RuleDefinition Definition { get; }

    /// <summary>Valida todas las reglas y las compila; el error lleva el código de la regla (<c>rule</c>).</summary>
    public static Result<CompiledRuleSet> Compile(RuleSetVersion source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in source.Rules)
        {
            var error = string.IsNullOrWhiteSpace(rule.Code) || !codes.Add(rule.Code)
                ? RuleErrors.RuleCodeInvalid
                : Validate(rule, source);
            if (error is not null)
            {
                return Result.Failure<CompiledRuleSet>(error.With("rule", rule.Code));
            }
        }

        // El código desempata, así que el orden no depende de cómo se cargaron las reglas.
        var rules = source.Rules
            .OrderBy(r => r.Priority).ThenBy(r => r.Code, StringComparer.Ordinal)
            .Select(r => new CompiledRule(
                r.Code,
                r.Combination,
                r.ValidFrom,
                r.ValidTo,
                r.Condition is null ? null : ConditionCompiler.Compile(r.Condition),
                new Dictionary<string, RuleValue>(r.Outcome, StringComparer.Ordinal).AsReadOnly()))
            .ToArray();
        return Result.Success(new CompiledRuleSet(source, rules));
    }

    /// <summary>La unidad como la lleva esta versión ese día; <c>null</c> si no la usa o no tiene valor.</summary>
    public ValueUnit? FindUnit(string code, DateOnly date) => _units.Find(code, date);

    /// <summary>Aplica las reglas vigentes ese día.</summary>
    /// <param name="context">Datos, creados con la misma definición que el conjunto.</param>
    /// <param name="date">Fecha contable o fiscal del documento.</param>
    /// <param name="explain">Incluye qué pasó con cada regla, también con las que no se aplicaron.</param>
    /// <returns>Falla si una condición usa una unidad sin valor en esa fecha.</returns>
    public Result<RuleEvaluation> Evaluate(RuleContext context, DateOnly date, bool explain = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Definition.Key != Definition.Key)
        {
            throw new ArgumentException(
                $"El contexto es de '{context.Definition.Key}' y las reglas, de '{Definition.Key}'.", nameof(context));
        }

        var state = new EvaluationState(context, date, _units);
        var applied = new List<AppliedRule>();
        var trace = new List<RuleTrace>();
        var excluded = false;
        foreach (var rule in _rules)
        {
            var isValid = rule.ValidFrom <= date && (rule.ValidTo is null || date <= rule.ValidTo);
            if (!isValid || excluded)
            {
                if (explain)
                {
                    trace.Add(new RuleTrace(rule.Code, isValid ? RuleStatus.Excluded : RuleStatus.OutOfValidity, null));
                }

                continue;
            }

            var condition = rule.Condition?.Invoke(state);
            if (state.Error is { } error)
            {
                return Result.Failure<RuleEvaluation>(error.With("rule", rule.Code));
            }

            var matched = condition?.Passed ?? true;
            if (explain)
            {
                trace.Add(new RuleTrace(rule.Code, matched ? RuleStatus.Applied : RuleStatus.NotMatched, condition));
            }

            if (!matched)
            {
                continue;
            }

            var outcome = ResolveUnits(rule.Outcome, state);
            if (state.Error is { } unitError)
            {
                return Result.Failure<RuleEvaluation>(unitError.With("rule", rule.Code));
            }

            applied.Add(new AppliedRule(rule.Code, outcome, condition));
            excluded = rule.Combination == RuleCombination.Exclusive;
            if (excluded && !explain)
            {
                break;
            }
        }

        return Result.Success(new RuleEvaluation(Id, Code, Version, date, applied, trace));
    }

    /// <summary>El resultado con los importes que están en una unidad ya multiplicados por su valor.</summary>
    private IReadOnlyDictionary<string, RuleValue> ResolveUnits(IReadOnlyDictionary<string, RuleValue> outcome, EvaluationState state)
    {
        Dictionary<string, RuleValue>? resolved = null;
        foreach (var field in Definition.Outcome)
        {
            if (field.UnitField is { } unitField && outcome.TryGetValue(unitField, out var unit) &&
                outcome.TryGetValue(field.Key, out var quantity) && state.UnitValue(unit.Text) is { } value)
            {
                resolved ??= new Dictionary<string, RuleValue>(outcome, StringComparer.Ordinal);
                resolved[field.Key] = RuleValue.From(quantity.Number * value);
            }
        }

        return resolved ?? outcome;
    }

    private static Error? Validate(Rule rule, RuleSetVersion source)
    {
        if (rule.ValidTo < rule.ValidFrom)
        {
            return RuleErrors.ValidityInverted;
        }

        if (RuleValueReader.ValidateOutcome(rule.Outcome, source.Definition) is { } outcomeError)
        {
            return outcomeError;
        }

        if (rule.Condition is not null && RuleConditionValidator.Validate(rule.Condition, source.Definition) is { } conditionError)
        {
            return conditionError;
        }

        foreach (var unit in rule.ReferencedUnits(source.Definition))
        {
            if (!source.Units.Contains(unit))
            {
                return RuleErrors.ValueUnitUnknown.With("unit", unit);
            }

            if (!source.Definition.AllowsLinkedUnits && source.Units.IsLinked(unit))
            {
                return RuleErrors.ValueUnitRateNotSupported.With("unit", unit);
            }
        }

        return null;
    }

    private sealed record CompiledRule(
        string Code,
        RuleCombination Combination,
        DateOnly ValidFrom,
        DateOnly? ValidTo,
        CompiledCondition? Condition,
        IReadOnlyDictionary<string, RuleValue> Outcome);
}
