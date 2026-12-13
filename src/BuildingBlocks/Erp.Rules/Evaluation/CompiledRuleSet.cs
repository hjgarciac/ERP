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

            applied.Add(new AppliedRule(rule.Code, rule.Outcome, condition));
            excluded = rule.Combination == RuleCombination.Exclusive;
            if (excluded && !explain)
            {
                break;
            }
        }

        return Result.Success(new RuleEvaluation(Id, Code, Version, date, applied, trace));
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

        if (rule.Condition is null)
        {
            return null;
        }

        return RuleConditionValidator.Validate(rule.Condition, source.Definition) ??
               (UnitsIn(rule.Condition).FirstOrDefault(u => !source.Units.Contains(u)) is { } unknown
                   ? RuleErrors.ValueUnitUnknown.With("unit", unknown)
                   : null);
    }

    private static IEnumerable<string> UnitsIn(RuleCondition condition) => condition switch
    {
        AllCondition all => all.Conditions.SelectMany(UnitsIn),
        AnyCondition any => any.Conditions.SelectMany(UnitsIn),
        NotCondition not => UnitsIn(not.Condition),
        ComparisonCondition comparison => comparison.Operands.OfType<UnitsOperand>().Select(u => u.Unit),
        _ => [],
    };

    private sealed record CompiledRule(
        string Code,
        RuleCombination Combination,
        DateOnly ValidFrom,
        DateOnly? ValidTo,
        CompiledCondition? Condition,
        IReadOnlyDictionary<string, RuleValue> Outcome);
}
