using System.Text.Json;
using Erp.Rules;
using Erp.Rules.Conditions;
using Erp.Rules.Evaluation;

namespace Erp.UnitTests.Rules;

/// <summary>Un tipo de reglas inventado con un atributo de cada clase.</summary>
internal static class RuleFixtures
{
    public static readonly DateOnly Today = new(2026, 6, 15);

    public static readonly RuleDefinition Definition = new(
        "sample.approval",
        [
            new RuleField("document.total", RuleValueKind.Number),
            new RuleField("document.date", RuleValueKind.Date),
            new RuleField("line.category", RuleValueKind.Text) { Options = ["goods", "services", "other"] },
            new RuleField("party.region", RuleValueKind.Text),
            new RuleField("party.is_new", RuleValueKind.Boolean),
        ],
        [
            new RuleField("level", RuleValueKind.Number) { Required = true },
            new RuleField("note", RuleValueKind.Text),
        ]);

    public static readonly ValueUnitTable Units = ValueUnitTable.Create(
    [
        new ValueUnit("REF", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), 100m),
        new ValueUnit("REF", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 110.5m),
    ]).Value;

    public static Rule Rule(
        string code,
        int priority = 10,
        RuleCombination combination = RuleCombination.Cumulative,
        DateOnly? from = null,
        DateOnly? to = null,
        RuleCondition? condition = null,
        decimal level = 1m) =>
        new(code, priority, combination, from ?? new DateOnly(2026, 1, 1), to, condition,
            new Dictionary<string, RuleValue> { ["level"] = RuleValue.From(level) });

    public static RuleSetVersion Version(params Rule[] rules) => new(Guid.NewGuid(), "sample", 3, Definition, rules, Units);

    public static CompiledRuleSet Compile(params Rule[] rules)
    {
        var compiled = CompiledRuleSet.Compile(Version(rules));
        compiled.IsSuccess.ShouldBeTrue(compiled.Error.Code);
        return compiled.Value;
    }

    public static RuleContext Context(params (string Key, RuleValue Value)[] values) =>
        RuleContext.Create(Definition, values.ToDictionary(v => v.Key, v => v.Value)).Value;

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    public static RuleCondition Condition(string json)
    {
        var read = RuleConditionJson.Read(Json(json), Definition);
        read.IsSuccess.ShouldBeTrue(read.Error.Code);
        return read.Value;
    }

    /// <summary>Si la condición se cumple con ese contexto.</summary>
    public static bool Matches(string condition, RuleContext context, DateOnly? date = null) =>
        Compile(Rule("r", from: DateOnly.MinValue, condition: Condition(condition))).Evaluate(context, date ?? Today).Value.Applied.Count == 1;
}
