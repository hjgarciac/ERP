using System.Text.Json.Nodes;

namespace Erp.Rules.Conditions;

/// <summary>
/// JSON Schema (2020-12) de las condiciones de un tipo de reglas, generado de sus atributos. Es para editores y para quien
/// escribe paquetes de reglas; quien decide es <see cref="RuleConditionJson.Read"/>, que además da errores con su ruta y
/// comprueba lo que el esquema no expresa (rangos invertidos y tamaño).
/// </summary>
public static class RuleConditionSchema
{
    public static JsonObject Create(RuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var alternatives = new JsonArray(
            Object(("op", Enum([RuleConditionJson.And, RuleConditionJson.Or])), ("conditions", List(Condition()))),
            Object(("op", Enum([RuleConditionJson.Not])), ("condition", Condition())));
        if (definition.Attributes.Count > 0)
        {
            alternatives.Add(
                Object(("op", Enum([RuleConditionJson.Exists])), ("attribute", Enum(definition.Attributes.Select(a => a.Key)))));
        }

        foreach (var field in definition.Attributes)
        {
            AddComparisons(alternatives, field);
        }

        return new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["title"] = definition.Key,
            ["$ref"] = "#/$defs/condition",
            ["$defs"] = new JsonObject { ["condition"] = new JsonObject { ["oneOf"] = alternatives } },
        };
    }

    private static void AddComparisons(JsonArray alternatives, RuleField field)
    {
        string[] Names(params RuleOperator[] operators) =>
            [.. operators.Where(o => RuleConditionValidator.Allows(o, field.Kind)).Select(RuleConditionJson.NameOf)];

        alternatives.Add(Object(
            ("op", Enum(Names(
                RuleOperator.Equal, RuleOperator.NotEqual, RuleOperator.GreaterThan, RuleOperator.GreaterThanOrEqual,
                RuleOperator.LessThan, RuleOperator.LessThanOrEqual))),
            ("attribute", Enum([field.Key])),
            ("value", Operand(field))));
        if (Names(RuleOperator.In, RuleOperator.NotIn) is { Length: > 0 } lists)
        {
            alternatives.Add(Object(("op", Enum(lists)), ("attribute", Enum([field.Key])), ("values", List(Value(field)))));
        }

        if (Names(RuleOperator.Between) is { Length: > 0 } ranges)
        {
            alternatives.Add(Object(
                ("op", Enum(ranges)), ("attribute", Enum([field.Key])), ("from", Operand(field)), ("to", Operand(field))));
        }
    }

    private static JsonObject Operand(RuleField field) => field.Kind == RuleValueKind.Number
        ? new JsonObject { ["anyOf"] = new JsonArray(Value(field), Object(("units", Number()), ("of", Text()))) }
        : Value(field);

    private static JsonObject Value(RuleField field) => field.Kind switch
    {
        RuleValueKind.Number => Number(),
        RuleValueKind.Boolean => new JsonObject { ["type"] = "boolean" },
        RuleValueKind.Date => new JsonObject { ["type"] = "string", ["format"] = "date" },
        _ when field.Options.Count > 0 => Enum(field.Options),
        _ => new JsonObject { ["type"] = "string", ["maxLength"] = RuleValueReader.TextMaxLength },
    };

    private static JsonObject Number() => new()
    {
        ["anyOf"] = new JsonArray(
            new JsonObject { ["type"] = "number" },
            new JsonObject { ["type"] = "string", ["pattern"] = @"^[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)$" }),
    };

    private static JsonObject Text() => new() { ["type"] = "string", ["minLength"] = 1 };

    private static JsonObject Condition() => new() { ["$ref"] = "#/$defs/condition" };

    private static JsonObject List(JsonObject items) => new() { ["type"] = "array", ["minItems"] = 1, ["items"] = items };

    private static JsonObject Enum(IEnumerable<string> values) =>
        new() { ["enum"] = new JsonArray([.. values.Select(v => (JsonNode)JsonValue.Create(v))]) };

    private static JsonObject Object(params (string Name, JsonObject Schema)[] properties) => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)JsonValue.Create(p.Name))]),
        ["properties"] = new JsonObject(properties.Select(p => KeyValuePair.Create(p.Name, (JsonNode?)p.Schema))),
    };
}
