using Erp.Rules.Conditions;
using Erp.SharedKernel.Results;

namespace Erp.Rules.Evaluation;

/// <summary>Lo que necesita una condición compilada en una evaluación.</summary>
internal sealed class EvaluationState(RuleContext context, DateOnly date, ValueUnitTable units)
{
    public RuleContext Context => context;

    /// <summary>Primer problema que impide saber el resultado; la evaluación completa falla.</summary>
    public Error? Error { get; private set; }

    public decimal? UnitValue(string code)
    {
        if (units.Find(code, date) is not { } unit)
        {
            Error ??= RuleErrors.ValueUnitNotAvailable.With("unit", code).With("date", date);
            return null;
        }

        if (unit.Rate is not { } rate)
        {
            return unit.Value;
        }

        if (!context.UnitValues.TryGetValue(code, out var value))
        {
            Error ??= RuleErrors.ValueUnitRateMissing.With("unit", code).With("date", date).With("currency", rate.Currency);
            return null;
        }

        if (value is <= 0 or > ValueUnitTable.MaxValue)
        {
            Error ??= RuleErrors.ValueUnitInvalid.With("unit", code);
            return null;
        }

        return value;
    }
}

internal delegate ConditionTrace CompiledCondition(EvaluationState state);

/// <summary>
/// Convierte una condición ya validada en un delegado. Se evalúa en el orden escrito y se deja de evaluar en cuanto se sabe
/// el resultado. La traza de una comparación se crea una sola vez, al compilar.
/// </summary>
internal static class ConditionCompiler
{
    public static CompiledCondition Compile(RuleCondition condition, string path = RuleConditionValidator.RootPath) => condition switch
    {
        AllCondition all => CompileGroup(RuleConditionJson.And, all.Conditions, path, stopsOn: false),
        AnyCondition any => CompileGroup(RuleConditionJson.Or, any.Conditions, path, stopsOn: true),
        NotCondition not => CompileNot(not, path),
        ExistsCondition exists => CompileLeaf(
            RuleConditionJson.Exists, exists.Attribute, path, state => state.Context.Find(exists.Attribute) is not null),
        ComparisonCondition comparison => CompileLeaf(
            RuleConditionJson.NameOf(comparison.Operator), comparison.Attribute, path, CompileComparison(comparison)),
        _ => throw new InvalidOperationException($"Condición desconocida: {condition.GetType().Name}."),
    };

    private static CompiledCondition CompileGroup(string op, IReadOnlyList<RuleCondition> conditions, string path, bool stopsOn)
    {
        var compiled = conditions.Select((c, i) => Compile(c, RuleConditionValidator.ChildPath(path, i))).ToArray();
        return state =>
        {
            var children = new List<ConditionTrace>(compiled.Length);
            // Select es perezoso: las que siguen a la decisiva no se evalúan.
            foreach (var child in compiled.Select(condition => condition(state)))
            {
                children.Add(child);
                if (child.Passed == stopsOn)
                {
                    return new ConditionTrace(path, op, null, stopsOn, children);
                }
            }

            return new ConditionTrace(path, op, null, !stopsOn, children);
        };
    }

    private static CompiledCondition CompileNot(NotCondition not, string path)
    {
        var compiled = Compile(not.Condition, RuleConditionValidator.NegatedPath(path));
        return state =>
        {
            var child = compiled(state);
            return new ConditionTrace(path, RuleConditionJson.Not, null, !child.Passed, [child]);
        };
    }

    private static CompiledCondition CompileLeaf(string op, string attribute, string path, Func<EvaluationState, bool> test)
    {
        var passed = new ConditionTrace(path, op, attribute, true, []);
        var failed = new ConditionTrace(path, op, attribute, false, []);
        return state => test(state) ? passed : failed;
    }

    private static Func<EvaluationState, bool> CompileComparison(ComparisonCondition comparison)
    {
        var attribute = comparison.Attribute;
        if (comparison.Operator is RuleOperator.In or RuleOperator.NotIn)
        {
            var values = comparison.Operands.Cast<LiteralOperand>().Select(o => o.Value).ToHashSet();
            var expected = comparison.Operator == RuleOperator.In;
            return state => state.Context.Find(attribute) is { } actual && values.Contains(actual) == expected;
        }

        var first = CompileOperand(comparison.Operands[0]);
        if (comparison.Operator == RuleOperator.Between)
        {
            var last = CompileOperand(comparison.Operands[1]);
            return state => state.Context.Find(attribute) is { } actual &&
                            first(state) is { } from && last(state) is { } to &&
                            actual.CompareTo(from) >= 0 && actual.CompareTo(to) <= 0;
        }

        Func<RuleValue, RuleValue, bool> compare = comparison.Operator switch
        {
            RuleOperator.Equal => (actual, value) => actual == value,
            RuleOperator.NotEqual => (actual, value) => actual != value,
            RuleOperator.GreaterThan => (actual, value) => actual.CompareTo(value) > 0,
            RuleOperator.GreaterThanOrEqual => (actual, value) => actual.CompareTo(value) >= 0,
            RuleOperator.LessThan => (actual, value) => actual.CompareTo(value) < 0,
            RuleOperator.LessThanOrEqual => (actual, value) => actual.CompareTo(value) <= 0,
            _ => throw new InvalidOperationException($"Operador desconocido: {comparison.Operator}."),
        };
        return state => state.Context.Find(attribute) is { } actual && first(state) is { } value && compare(actual, value);
    }

    private static Func<EvaluationState, RuleValue?> CompileOperand(RuleOperand operand) => operand switch
    {
        LiteralOperand literal => _ => literal.Value,
        UnitsOperand units => state => state.UnitValue(units.Unit) is { } value ? RuleValue.From(units.Quantity * value) : null,
        _ => throw new InvalidOperationException($"Operando desconocido: {operand.GetType().Name}."),
    };
}
