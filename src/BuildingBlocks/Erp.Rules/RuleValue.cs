using System.Globalization;

namespace Erp.Rules;

/// <summary>Tipos de dato que entiende el motor.</summary>
public enum RuleValueKind
{
    Text = 1,
    Number = 2,
    Boolean = 3,
    Date = 4,
}

/// <summary>
/// Valor con su tipo. Los números son <see cref="decimal"/> (1.0 y 1.00 son iguales) y los textos se comparan letra por
/// letra, distinguiendo mayúsculas.
/// </summary>
public sealed record RuleValue
{
    private readonly object _value;

    private RuleValue(RuleValueKind kind, object value)
    {
        Kind = kind;
        _value = value;
    }

    public RuleValueKind Kind { get; }

    public string Text => (string)_value;

    public decimal Number => (decimal)_value;

    public bool Boolean => (bool)_value;

    public DateOnly Date => (DateOnly)_value;

    public static RuleValue From(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new RuleValue(RuleValueKind.Text, value);
    }

    public static RuleValue From(decimal value) => new(RuleValueKind.Number, value);

    public static RuleValue From(bool value) => new(RuleValueKind.Boolean, value);

    public static RuleValue From(DateOnly value) => new(RuleValueKind.Date, value);

    /// <summary>Orden entre dos números o dos fechas.</summary>
    internal int CompareTo(RuleValue other) => Kind switch
    {
        RuleValueKind.Number => Number.CompareTo(other.Number),
        RuleValueKind.Date => Date.CompareTo(other.Date),
        _ => throw new InvalidOperationException($"Los valores de tipo {Kind} no tienen orden."),
    };

    public override string ToString() => Kind switch
    {
        RuleValueKind.Number => Number.ToString(CultureInfo.InvariantCulture),
        RuleValueKind.Boolean => Boolean ? "true" : "false",
        RuleValueKind.Date => Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => Text,
    };
}
