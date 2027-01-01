using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Erp.SharedKernel.Results;

namespace Erp.Rules;

/// <summary>Lee valores de JSON según el tipo registrado.</summary>
public static class RuleValueReader
{
    public const int TextMaxLength = 500;

    /// <summary>Mayor que cualquier importe o cantidad del sistema.</summary>
    public const decimal NumberMaxMagnitude = 1_000_000_000_000_000_000m;

    /// <summary>
    /// Los números se aceptan también como texto (<c>"0.1"</c>): un navegador no puede enviar todos los decimales de otro modo.
    /// </summary>
    /// <returns><c>null</c> si no es del tipo del campo.</returns>
    public static RuleValue? Read(JsonElement element, RuleField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var value = field.Kind switch
        {
            RuleValueKind.Text when element.ValueKind == JsonValueKind.String => RuleValue.From(element.GetString()!),
            RuleValueKind.Number when ReadNumber(element) is { } number => RuleValue.From(number),
            RuleValueKind.Boolean when element.ValueKind is JsonValueKind.True or JsonValueKind.False =>
                RuleValue.From(element.GetBoolean()),
            RuleValueKind.Date when element.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(
                element.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => RuleValue.From(date),
            _ => null,
        };
        return value is not null && Accepts(field, value) ? value : null;
    }

    internal static decimal? ReadNumber(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Number when element.TryGetDecimal(out var number) => number,
        JsonValueKind.String when decimal.TryParse(
            element.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
            out var number) => number,
        _ => null,
    };

    /// <summary>Lee el resultado de una regla: solo campos registrados y todos los obligatorios.</summary>
    public static Result<IReadOnlyDictionary<string, RuleValue>> ReadOutcome(JsonElement element, RuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var values = ReadObject(element, definition.TryGetOutcome, key => RuleErrors.OutcomeFieldNotRegistered.With("field", key));
        return values.IsSuccess && ValidateOutcome(values.Value, definition) is { } error
            ? Result.Failure<IReadOnlyDictionary<string, RuleValue>>(error)
            : values;
    }

    /// <summary>Lee un contexto; un atributo con <c>null</c> cuenta como ausente.</summary>
    public static Result<RuleContext> ReadContext(JsonElement element, RuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var values = ReadObject(element, definition.TryGetAttribute, key => RuleErrors.AttributeNotRegistered.With("attribute", key));
        return values.IsSuccess ? RuleContext.Create(definition, values.Value) : Result.Failure<RuleContext>(values.Error);
    }

    internal static Error? ValidateOutcome(IReadOnlyDictionary<string, RuleValue> outcome, RuleDefinition definition)
    {
        foreach (var (key, value) in outcome)
        {
            if (!definition.TryGetOutcome(key, out var field))
            {
                return RuleErrors.OutcomeFieldNotRegistered.With("field", key);
            }

            if (!Accepts(field, value))
            {
                return RuleErrors.ValueInvalid.With("field", key);
            }
        }

        foreach (var amount in definition.Outcome.Where(f => f.UnitField is not null && outcome.ContainsKey(f.UnitField)))
        {
            // Una unidad sin su cantidad es un importe que falta, no un cero.
            if (!outcome.TryGetValue(amount.Key, out var quantity) || quantity.Number is < 0 or > ValueUnitTable.MaxQuantity)
            {
                return RuleErrors.ValueInvalid.With("field", amount.Key);
            }
        }

        return definition.Outcome.FirstOrDefault(f => f.Required && !outcome.ContainsKey(f.Key)) is { } missing
            ? RuleErrors.OutcomeFieldRequired.With("field", missing.Key)
            : null;
    }

    internal static bool Accepts(RuleField field, RuleValue value) =>
        value.Kind == field.Kind && value.Kind switch
        {
            RuleValueKind.Text => value.Text.Length <= TextMaxLength &&
                                  (field.Options.Count == 0 || field.Options.Contains(value.Text, StringComparer.Ordinal)),
            RuleValueKind.Number => Math.Abs(value.Number) <= NumberMaxMagnitude,
            _ => true,
        };

    private delegate bool FieldLookup(string key, [NotNullWhen(true)] out RuleField? field);

    private static Result<IReadOnlyDictionary<string, RuleValue>> ReadObject(
        JsonElement element, FieldLookup lookup, Func<string, Error> notRegistered)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return Result.Failure<IReadOnlyDictionary<string, RuleValue>>(RuleErrors.ValueInvalid);
        }

        var values = new Dictionary<string, RuleValue>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!lookup(property.Name, out var field))
            {
                return Result.Failure<IReadOnlyDictionary<string, RuleValue>>(notRegistered(property.Name));
            }

            if (property.Value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (Read(property.Value, field) is not { } value || !values.TryAdd(property.Name, value))
            {
                return Result.Failure<IReadOnlyDictionary<string, RuleValue>>(RuleErrors.ValueInvalid.With("field", property.Name));
            }
        }

        return Result.Success<IReadOnlyDictionary<string, RuleValue>>(values);
    }
}
