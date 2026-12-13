using Erp.SharedKernel.Results;

namespace Erp.Rules;

/// <summary>Los datos sobre los que se evalúan las reglas: solo atributos registrados y con su tipo. Inmutable.</summary>
public sealed class RuleContext
{
    private readonly Dictionary<string, RuleValue> _values;

    private RuleContext(RuleDefinition definition, Dictionary<string, RuleValue> values)
    {
        Definition = definition;
        _values = values;
    }

    public RuleDefinition Definition { get; }

    public IReadOnlyDictionary<string, RuleValue> Values => _values;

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

        return Result.Success(new RuleContext(definition, new Dictionary<string, RuleValue>(values, StringComparer.Ordinal)));
    }

    internal RuleValue? Find(string attribute) => _values.GetValueOrDefault(attribute);
}
