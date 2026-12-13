namespace Erp.Rules.Conditions;

/// <summary>Operadores que comparan un atributo con uno o varios valores.</summary>
public enum RuleOperator
{
    Equal = 1,
    NotEqual = 2,
    In = 3,
    NotIn = 4,
    GreaterThan = 5,
    GreaterThanOrEqual = 6,
    LessThan = 7,
    LessThanOrEqual = 8,

    /// <summary>Con ambos extremos incluidos.</summary>
    Between = 9,
}

/// <summary>
/// Condición declarativa; en JSON, ver <see cref="RuleConditionJson"/>. Si el contexto no trae el atributo, toda comparación
/// da falso, también <c>neq</c> y <c>not_in</c>: para preguntar por la ausencia está <see cref="ExistsCondition"/>.
/// </summary>
public abstract record RuleCondition
{
    private protected RuleCondition()
    {
    }

    /// <summary>Códigos de las unidades de valor que usa; puede repetirlos.</summary>
    public IEnumerable<string> ReferencedUnits() => this switch
    {
        AllCondition all => all.Conditions.SelectMany(c => c.ReferencedUnits()),
        AnyCondition any => any.Conditions.SelectMany(c => c.ReferencedUnits()),
        NotCondition not => not.Condition.ReferencedUnits(),
        ComparisonCondition comparison => comparison.Operands.OfType<UnitsOperand>().Select(u => u.Unit),
        _ => [],
    };
}

/// <summary>Se cumplen todas.</summary>
public sealed record AllCondition(IReadOnlyList<RuleCondition> Conditions) : RuleCondition;

/// <summary>Se cumple al menos una.</summary>
public sealed record AnyCondition(IReadOnlyList<RuleCondition> Conditions) : RuleCondition;

/// <summary>No se cumple.</summary>
public sealed record NotCondition(RuleCondition Condition) : RuleCondition;

/// <summary>El contexto trae el atributo.</summary>
public sealed record ExistsCondition(string Attribute) : RuleCondition;

/// <summary>Compara un atributo con uno o varios valores.</summary>
/// <param name="Attribute">Atributo del contexto.</param>
/// <param name="Operator">Operador.</param>
/// <param name="Operands">Uno; dos (desde, hasta) en <c>between</c>; uno o más en <c>in</c> y <c>not_in</c>.</param>
public sealed record ComparisonCondition(string Attribute, RuleOperator Operator, IReadOnlyList<RuleOperand> Operands) : RuleCondition;

/// <summary>Con qué se compara un atributo.</summary>
public abstract record RuleOperand
{
    private protected RuleOperand()
    {
    }
}

/// <summary>Un valor fijo.</summary>
public sealed record LiteralOperand(RuleValue Value) : RuleOperand;

/// <summary>Tantas unidades de valor, al valor que tengan en la fecha de evaluación. No se redondea.</summary>
public sealed record UnitsOperand(decimal Quantity, string Unit) : RuleOperand;
