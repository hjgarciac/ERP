using Erp.SharedKernel.Results;

namespace Erp.Rules.Conditions;

/// <summary>Comprueba una condición contra los atributos registrados. Lo leído de JSON y lo creado en código pasan por aquí.</summary>
public static class RuleConditionValidator
{
    public const int MaxDepth = 10;
    public const int MaxNodes = 200;
    public const int MaxListValues = 1000;

    /// <summary>Raíz de las rutas de los errores y de la traza.</summary>
    public const string RootPath = "$";

    /// <summary>Valida la condición completa.</summary>
    /// <returns>El primer problema, con su <c>path</c>, o <c>null</c> si es válida.</returns>
    public static Error? Validate(RuleCondition condition, RuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(definition);
        var nodes = 0;
        return Check(condition, definition, RootPath, 1, ref nodes);
    }

    internal static string ChildPath(string path, int index) => $"{path}.conditions[{index}]";

    internal static string NegatedPath(string path) => path + ".condition";

    private static Error? Check(RuleCondition condition, RuleDefinition definition, string path, int depth, ref int nodes)
    {
        if (depth > MaxDepth || ++nodes > MaxNodes)
        {
            return RuleErrors.ConditionTooComplex.With("path", path);
        }

        switch (condition)
        {
            case AllCondition all:
                return CheckGroup(all.Conditions, definition, path, depth, ref nodes);
            case AnyCondition any:
                return CheckGroup(any.Conditions, definition, path, depth, ref nodes);
            case NotCondition not:
                return Check(not.Condition, definition, NegatedPath(path), depth + 1, ref nodes);
            case ExistsCondition exists:
                return definition.TryGetAttribute(exists.Attribute, out _) ? null : NotRegistered(exists.Attribute, path);
            case ComparisonCondition comparison:
                return definition.TryGetAttribute(comparison.Attribute, out var field)
                    ? CheckComparison(comparison, field, path)
                    : NotRegistered(comparison.Attribute, path);
            default:
                throw new InvalidOperationException($"Condición desconocida: {condition.GetType().Name}.");
        }
    }

    // Un grupo vacío sería «siempre» o «nunca» según el operador: casi seguro es un descuido.
    private static Error? CheckGroup(
        IReadOnlyList<RuleCondition> conditions, RuleDefinition definition, string path, int depth, ref int nodes)
    {
        if (conditions.Count == 0)
        {
            return RuleErrors.ConditionMalformed.With("path", path);
        }

        for (var i = 0; i < conditions.Count; i++)
        {
            if (Check(conditions[i], definition, ChildPath(path, i), depth + 1, ref nodes) is { } error)
            {
                return error;
            }
        }

        return null;
    }

    private static Error? CheckComparison(ComparisonCondition comparison, RuleField field, string path)
    {
        if (!Allows(comparison.Operator, field.Kind))
        {
            return RuleErrors.OperatorNotAllowed.With("path", path).With("attribute", field.Key)
                .With("operator", RuleConditionJson.NameOf(comparison.Operator));
        }

        var operands = comparison.Operands;
        var isList = comparison.Operator is RuleOperator.In or RuleOperator.NotIn;
        var validCount = isList ? operands.Count > 0 : operands.Count == (comparison.Operator == RuleOperator.Between ? 2 : 1);
        if (!validCount)
        {
            return RuleErrors.ConditionMalformed.With("path", path);
        }

        if (operands.Count > MaxListValues)
        {
            return RuleErrors.ConditionTooComplex.With("path", path);
        }

        if (!operands.All(o => Accepts(o, field, isList)))
        {
            return RuleErrors.ValueInvalid.With("path", path).With("field", field.Key);
        }

        return comparison.Operator == RuleOperator.Between && IsInverted(operands[0], operands[1])
            ? RuleErrors.RangeInverted.With("path", path).With("attribute", field.Key)
            : null;
    }

    private static bool Accepts(RuleOperand operand, RuleField field, bool isList) => operand switch
    {
        LiteralOperand literal => RuleValueReader.Accepts(field, literal.Value),
        UnitsOperand units => field.Kind == RuleValueKind.Number && !isList && !string.IsNullOrWhiteSpace(units.Unit) &&
                              units.Quantity is >= 0 and <= ValueUnitTable.MaxQuantity,
        _ => false,
    };

    /// <summary>Si mezcla unidades y valores fijos depende de la fecha; ahí un rango invertido simplemente no se cumple.</summary>
    private static bool IsInverted(RuleOperand from, RuleOperand to) => (from, to) switch
    {
        (LiteralOperand a, LiteralOperand b) => a.Value.CompareTo(b.Value) > 0,
        (UnitsOperand a, UnitsOperand b) when a.Unit == b.Unit => a.Quantity > b.Quantity,
        _ => false,
    };

    internal static bool Allows(RuleOperator @operator, RuleValueKind kind) => @operator switch
    {
        RuleOperator.Equal or RuleOperator.NotEqual => true,
        RuleOperator.In or RuleOperator.NotIn => kind != RuleValueKind.Boolean,
        _ => kind is RuleValueKind.Number or RuleValueKind.Date,
    };

    private static Error NotRegistered(string attribute, string path) =>
        RuleErrors.AttributeNotRegistered.With("path", path).With("attribute", attribute);
}
