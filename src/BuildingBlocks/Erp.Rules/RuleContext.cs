using Erp.SharedKernel.Results;

namespace Erp.Rules;

/// <summary>Los datos sobre los que se evalúan las reglas: solo atributos registrados y con su tipo. Inmutable.</summary>
public sealed class RuleContext
{
    private readonly Dictionary<string, RuleValue> _values;

    private RuleContext(RuleDefinition definition, Dictionary<string, RuleValue> values, IReadOnlyDictionary<string, decimal> unitValues)
    {
        Definition = definition;
        _values = values;
        UnitValues = unitValues;
    }

    public RuleDefinition Definition { get; }

    public IReadOnlyDictionary<string, RuleValue> Values => _values;

    /// <summary>Lo que vale en la fecha de evaluación cada unidad ligada a una tasa. Las de valor fijo no van aquí: salen de la versión.</summary>
    public IReadOnlyDictionary<string, decimal> UnitValues { get; }

    public static Result<RuleContext> Create(RuleDefinition definition, IReadOnlyDictionary<string, RuleValue> values)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(values);
        foreach (var (key, value) in values)
        {
            if (!definition.TryGetAttribute(key, out var field))
            {
                return Result.Failure<RuleContext>(RuleErrors.AttributeNotRegistered.With("attribute", key));
            }

            if (!RuleValueReader.Accepts(field, value))
            {
                return Result.Failure<RuleContext>(RuleErrors.ValueInvalid.With("field", key));
            }
        }

        return Result.Success(new RuleContext(definition, new Dictionary<string, RuleValue>(values, StringComparer.Ordinal), new Dictionary<string, decimal>()));
    }

    /// <summary>Los mismos datos con los valores de las unidades ligadas a una tasa.</summary>
    public RuleContext WithUnitValues(IReadOnlyDictionary<string, decimal> unitValues)
    {
        ArgumentNullException.ThrowIfNull(unitValues);
        return new RuleContext(Definition, _values, new Dictionary<string, decimal>(unitValues, StringComparer.Ordinal));
    }

    internal RuleValue? Find(string attribute) => _values.GetValueOrDefault(attribute);
}
