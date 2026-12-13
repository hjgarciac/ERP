using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.SharedKernel.Results;

namespace Erp.Rules.Conditions;

/// <summary>
/// Formato JSON de las condiciones:
/// <code>
/// { "op": "and", "conditions": [
///   { "op": "in", "attribute": "line.category", "values": ["a", "b"] },
///   { "op": "between", "attribute": "document.date", "from": "2026-01-01", "to": "2026-12-31" },
///   { "op": "gte", "attribute": "document.total", "value": { "units": 27, "of": "REFERENCE" } },
///   { "op": "not", "condition": { "op": "exists", "attribute": "party.region" } } ] }
/// </code>
/// Una propiedad de más, de menos o repetida es un error: ignorarla cambiaría el sentido de la regla sin avisar.
/// </summary>
public static class RuleConditionJson
{
    internal const string And = "and";
    internal const string Or = "or";
    internal const string Not = "not";
    internal const string Exists = "exists";

    internal static readonly IReadOnlyList<(string Name, RuleOperator Operator)> Operators =
    [
        ("eq", RuleOperator.Equal),
        ("neq", RuleOperator.NotEqual),
        ("in", RuleOperator.In),
        ("not_in", RuleOperator.NotIn),
        ("gt", RuleOperator.GreaterThan),
        ("gte", RuleOperator.GreaterThanOrEqual),
        ("lt", RuleOperator.LessThan),
        ("lte", RuleOperator.LessThanOrEqual),
        ("between", RuleOperator.Between),
    ];

    /// <summary>Lee y valida una condición; el error lleva la ruta (<c>$.conditions[1]</c>) donde está el problema.</summary>
    public static Result<RuleCondition> Read(JsonElement element, RuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var read = ReadNode(element, definition, RuleConditionValidator.RootPath, 1);
        return read.IsSuccess && RuleConditionValidator.Validate(read.Value, definition) is { } error
            ? Result.Failure<RuleCondition>(error)
            : read;
    }

    public static JsonObject Write(RuleCondition condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        return condition switch
        {
            AllCondition all => Group(And, all.Conditions),
            AnyCondition any => Group(Or, any.Conditions),
            NotCondition not => new JsonObject { ["op"] = Not, ["condition"] = Write(not.Condition) },
            ExistsCondition exists => new JsonObject { ["op"] = Exists, ["attribute"] = exists.Attribute },
            ComparisonCondition comparison => WriteComparison(comparison),
            _ => throw new InvalidOperationException($"Condición desconocida: {condition.GetType().Name}."),
        };
    }

    public static JsonNode WriteValue(RuleValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Kind switch
        {
            RuleValueKind.Number => JsonValue.Create(value.Number),
            RuleValueKind.Boolean => JsonValue.Create(value.Boolean),
            _ => JsonValue.Create(value.ToString()),
        };
    }

    internal static string NameOf(RuleOperator @operator) => Operators.First(o => o.Operator == @operator).Name;

    private static JsonObject Group(string op, IReadOnlyList<RuleCondition> conditions) =>
        new() { ["op"] = op, ["conditions"] = new JsonArray([.. conditions.Select(Write)]) };

    private static JsonObject WriteComparison(ComparisonCondition comparison)
    {
        var json = new JsonObject { ["op"] = NameOf(comparison.Operator), ["attribute"] = comparison.Attribute };
        switch (comparison.Operator)
        {
            case RuleOperator.In or RuleOperator.NotIn:
                json["values"] = new JsonArray([.. comparison.Operands.Select(WriteOperand)]);
                break;
            case RuleOperator.Between:
                json["from"] = WriteOperand(comparison.Operands[0]);
                json["to"] = WriteOperand(comparison.Operands[1]);
                break;
            default:
                json["value"] = WriteOperand(comparison.Operands[0]);
                break;
        }

        return json;
    }

    private static JsonNode WriteOperand(RuleOperand operand) => operand switch
    {
        LiteralOperand literal => WriteValue(literal.Value),
        UnitsOperand units => new JsonObject { ["units"] = units.Quantity, ["of"] = units.Unit },
        _ => throw new InvalidOperationException($"Operando desconocido: {operand.GetType().Name}."),
    };

    private static Result<RuleCondition> ReadNode(JsonElement element, RuleDefinition definition, string path, int depth)
    {
        // Se corta aquí, y no solo al validar, para no agotar la pila con un JSON hostil.
        if (depth > RuleConditionValidator.MaxDepth)
        {
            return Fail(RuleErrors.ConditionTooComplex, path);
        }

        if (ReadText(element, "op") is not { } op)
        {
            return Fail(RuleErrors.ConditionMalformed, path);
        }

        switch (op)
        {
            case And or Or:
                return ReadGroup(op, element, definition, path, depth);
            case Not:
                if (!HasExactly(element, "op", "condition"))
                {
                    return Fail(RuleErrors.ConditionMalformed, path);
                }

                var negated = ReadNode(
                    element.GetProperty("condition"), definition, RuleConditionValidator.NegatedPath(path), depth + 1);
                return negated.IsSuccess ? Result.Success<RuleCondition>(new NotCondition(negated.Value)) : negated;
            case Exists:
                return HasExactly(element, "op", "attribute") && ReadText(element, "attribute") is { } attribute
                    ? Result.Success<RuleCondition>(new ExistsCondition(attribute))
                    : Fail(RuleErrors.ConditionMalformed, path);
            default:
                var known = Operators.FirstOrDefault(o => o.Name == op);
                return known.Name is null
                    ? Result.Failure<RuleCondition>(RuleErrors.OperatorUnknown.With("path", path).With("operator", op))
                    : ReadComparison(known.Operator, element, definition, path);
        }
    }

    private static Result<RuleCondition> ReadGroup(string op, JsonElement element, RuleDefinition definition, string path, int depth)
    {
        if (!HasExactly(element, "op", "conditions") ||
            element.GetProperty("conditions") is not { ValueKind: JsonValueKind.Array } children)
        {
            return Fail(RuleErrors.ConditionMalformed, path);
        }

        var conditions = new List<RuleCondition>();
        foreach (var child in children.EnumerateArray())
        {
            var read = ReadNode(child, definition, RuleConditionValidator.ChildPath(path, conditions.Count), depth + 1);
            if (read.IsFailure)
            {
                return read;
            }

            conditions.Add(read.Value);
        }

        return Result.Success<RuleCondition>(op == And ? new AllCondition(conditions) : new AnyCondition(conditions));
    }

    private static Result<RuleCondition> ReadComparison(
        RuleOperator @operator, JsonElement element, RuleDefinition definition, string path)
    {
        string[] operandNames = @operator switch
        {
            RuleOperator.In or RuleOperator.NotIn => ["values"],
            RuleOperator.Between => ["from", "to"],
            _ => ["value"],
        };
        if (!HasExactly(element, ["op", "attribute", .. operandNames]) || ReadText(element, "attribute") is not { } attribute)
        {
            return Fail(RuleErrors.ConditionMalformed, path);
        }

        // Sin el tipo del atributo no se sabe cómo leer los valores.
        if (!definition.TryGetAttribute(attribute, out var field))
        {
            return Result.Failure<RuleCondition>(RuleErrors.AttributeNotRegistered.With("path", path).With("attribute", attribute));
        }

        var values = operandNames.Select(element.GetProperty).ToList();
        if (operandNames is ["values"])
        {
            if (values[0].ValueKind != JsonValueKind.Array)
            {
                return Fail(RuleErrors.ConditionMalformed, path);
            }

            values = [.. values[0].EnumerateArray()];
        }

        var operands = new List<RuleOperand>(values.Count);
        foreach (var value in values)
        {
            if (ReadOperand(value, field) is not { } operand)
            {
                return Result.Failure<RuleCondition>(RuleErrors.ValueInvalid.With("path", path).With("field", field.Key));
            }

            operands.Add(operand);
        }

        return Result.Success<RuleCondition>(new ComparisonCondition(attribute, @operator, operands));
    }

    private static RuleOperand? ReadOperand(JsonElement element, RuleField field)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return RuleValueReader.Read(element, field) is { } value ? new LiteralOperand(value) : null;
        }

        return HasExactly(element, "units", "of") && RuleValueReader.ReadNumber(element.GetProperty("units")) is { } quantity &&
               ReadText(element, "of") is { } unit
            ? new UnitsOperand(quantity, unit)
            : null;
    }

    private static string? ReadText(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool HasExactly(JsonElement element, params string[] names)
    {
        var found = element.EnumerateObject().Select(p => p.Name).ToList();
        return found.Count == names.Length && names.All(found.Contains);
    }

    private static Result<RuleCondition> Fail(Error error, string path) => Result.Failure<RuleCondition>(error.With("path", path));
}
