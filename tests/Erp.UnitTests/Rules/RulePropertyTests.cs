using System.Text.Json;
using Erp.Rules;
using Erp.Rules.Conditions;
using Erp.Rules.Evaluation;
using FsCheck;
using FsCheck.Fluent;
using static Erp.UnitTests.Rules.RuleFixtures;

namespace Erp.UnitTests.Rules;

/// <summary>Propiedades que se cumplen con cualquier conjunto de reglas, contexto y fecha.</summary>
public sealed class RulePropertyTests
{
    private static readonly DateOnly FirstDay = new(2026, 1, 1);

    // Pocos valores distintos: así las reglas coinciden, empatan en prioridad y caen en sus días límite a menudo.
    private static readonly Gen<DateOnly> Dates = Gen.Choose(0, 12).Select(FirstDay.AddDays);

    private static readonly Gen<RuleValue> Numbers = Gen.Choose(-4, 4).Select(n => RuleValue.From(n * 55.25m));

    private static readonly Gen<ComparisonCondition> Comparisons = Gen.OneOf(
        from op in Gen.Elements(
            RuleOperator.Equal, RuleOperator.NotEqual, RuleOperator.GreaterThan, RuleOperator.GreaterThanOrEqual,
            RuleOperator.LessThan, RuleOperator.LessThanOrEqual)
        from operand in Gen.OneOf(
            Numbers.Select(n => (RuleOperand)new LiteralOperand(n)),
            Gen.Choose(0, 4).Select(q => (RuleOperand)new UnitsOperand(q * 0.5m, "REF")))
        select new ComparisonCondition("document.total", op, [operand]),
        from op in Gen.Elements(RuleOperator.In, RuleOperator.NotIn)
        from value in Gen.Elements("goods", "services")
        select new ComparisonCondition("line.category", op, [new LiteralOperand(RuleValue.From(value))]),
        from start in Dates
        from days in Gen.Choose(0, 5)
        select new ComparisonCondition(
            "document.date",
            RuleOperator.Between,
            [new LiteralOperand(RuleValue.From(start)), new LiteralOperand(RuleValue.From(start.AddDays(days)))]));

    private static readonly Gen<RuleCondition> Leaves = Gen.Frequency(
        (3, Comparisons.Select<ComparisonCondition, RuleCondition>(c => c)),
        (1, Gen.Elements("party.region", "party.is_new").Select<string, RuleCondition>(a => new ExistsCondition(a))));

    private static readonly Gen<RuleCondition> Conditions = ConditionsOf(3);

    private static readonly Gen<Rule> Rules =
        from priority in Gen.Choose(0, 3)
        from exclusive in Gen.Frequency((4, Gen.Constant(false)), (1, Gen.Constant(true)))
        from start in Dates
        from days in Gen.Choose(-1, 6)
        from condition in Gen.OneOf(Gen.Constant<RuleCondition?>(null), Conditions.Select<RuleCondition, RuleCondition?>(c => c))
        from level in Gen.Choose(1, 3)
        select Rule(
            "?",
            priority,
            exclusive ? RuleCombination.Exclusive : RuleCombination.Cumulative,
            start,
            days < 0 ? null : start.AddDays(days),
            condition,
            level);

    private static readonly Gen<RuleContext> Contexts =
        from total in Optional("document.total", Numbers)
        from date in Optional("document.date", Dates.Select(RuleValue.From))
        from category in Optional("line.category", Gen.Elements("goods", "services", "other").Select(RuleValue.From))
        from isNew in Optional("party.is_new", Gen.Elements(true, false).Select(RuleValue.From))
        select Context([.. total, .. date, .. category, .. isNew]);

    private static readonly Gen<Scenario> Scenarios =
        from rules in Gen.Choose(0, 8).SelectMany(n => Rules.ArrayOf(n))
        from context in Contexts
        from date in Dates
        from seed in Gen.Choose(0, int.MaxValue)
        select new Scenario([.. rules.Select((r, i) => r with { Code = $"r{i}" })], context, date, seed);

    [Fact]
    public void Same_version_and_input_always_give_the_same_output_whatever_the_load_order() => Check(scenario =>
    {
        var shuffled = scenario.Rules.ToArray();
        new Random(scenario.Seed).Shuffle(shuffled);
        var version = Version(scenario.Rules);
        var rules = CompiledRuleSet.Compile(version).Value;
        var reloaded = CompiledRuleSet.Compile(version with { Rules = shuffled }).Value;

        var first = Describe(rules.Evaluate(scenario.Context, scenario.Date, explain: true).Value);

        return first == Describe(rules.Evaluate(scenario.Context, scenario.Date, explain: true).Value) &&
               first == Describe(reloaded.Evaluate(scenario.Context, scenario.Date, explain: true).Value);
    });

    [Fact]
    public void Rules_out_of_validity_never_apply() => Check(scenario =>
        Applied(scenario).All(r => r.ValidFrom <= scenario.Date && (r.ValidTo is null || scenario.Date <= r.ValidTo)));

    [Fact]
    public void Removing_rules_out_of_validity_does_not_change_the_result() => Check(scenario =>
    {
        var current = scenario.Rules.Where(r => r.ValidFrom <= scenario.Date && !(r.ValidTo < scenario.Date)).ToArray();
        return Applied(scenario).SequenceEqual(Applied(scenario with { Rules = current }));
    });

    [Fact]
    public void Rules_apply_by_priority_and_then_by_code() => Check(scenario =>
    {
        var applied = Applied(scenario);
        return applied.SequenceEqual(applied.OrderBy(r => r.Priority).ThenBy(r => r.Code, StringComparer.Ordinal));
    });

    [Fact]
    public void Nothing_applies_after_an_exclusive_rule() => Check(scenario =>
        Applied(scenario).SkipLast(1).All(r => r.Combination == RuleCombination.Cumulative));

    [Fact]
    public void Explaining_does_not_change_what_applies() => Check(scenario =>
    {
        var rules = Compile(scenario.Rules);
        var evaluation = rules.Evaluate(scenario.Context, scenario.Date, explain: true).Value;
        return evaluation.Trace.Count == scenario.Rules.Length &&
               evaluation.Applied.Select(r => r.Code).SequenceEqual(Applied(scenario).Select(r => r.Code)) &&
               evaluation.Applied.Select(r => r.Code).SequenceEqual(
                   evaluation.Trace.Where(t => t.Status == RuleStatus.Applied).Select(t => t.Code));
    });

    [Fact]
    public void Negated_condition_gives_the_opposite() => Check(scenario =>
        scenario.Rules.Where(r => r.Condition is not null).All(r =>
            Holds(r.Condition!, scenario) != Holds(new NotCondition(r.Condition!), scenario)));

    [Fact]
    public void Condition_survives_being_written_and_read_as_json() => Check(scenario =>
        scenario.Rules.Where(r => r.Condition is not null).All(r =>
        {
            var json = RuleConditionJson.Write(r.Condition!).ToJsonString();
            var read = RuleConditionJson.Read(JsonDocument.Parse(json).RootElement, Definition).Value;
            return RuleConditionJson.Write(read).ToJsonString() == json && Holds(read, scenario) == Holds(r.Condition!, scenario);
        }));

    private static void Check(Func<Scenario, bool> property) =>
        Prop.ForAll(Scenarios.ToArbitrary(), property).Check(Config.QuickThrowOnFailure.WithMaxTest(500));

    private static Rule[] Applied(Scenario scenario)
    {
        var byCode = scenario.Rules.ToDictionary(r => r.Code);
        return [.. Compile(scenario.Rules).Evaluate(scenario.Context, scenario.Date).Value.Applied.Select(r => byCode[r.Code])];
    }

    private static bool Holds(RuleCondition condition, Scenario scenario) =>
        Compile(Rule("r", from: DateOnly.MinValue, condition: condition)).Evaluate(scenario.Context, scenario.Date).Value.Applied.Count == 1;

    private static string Describe(RuleEvaluation evaluation) => JsonSerializer.Serialize(new
    {
        Applied = evaluation.Applied.Select(r => new { r.Code, Outcome = string.Join(';', r.Outcome), r.Condition }),
        evaluation.Trace,
    });

    private static Gen<RuleCondition> ConditionsOf(int depth)
    {
        if (depth == 0)
        {
            return Leaves;
        }

        var inner = ConditionsOf(depth - 1);
        var several = Gen.Choose(1, 3).SelectMany(n => inner.ArrayOf(n));
        return Gen.Frequency(
            (3, Leaves),
            (1, several.Select(c => (RuleCondition)new AllCondition(c))),
            (1, several.Select(c => (RuleCondition)new AnyCondition(c))),
            (1, inner.Select(c => (RuleCondition)new NotCondition(c))));
    }

    private static Gen<(string Key, RuleValue Value)[]> Optional(string key, Gen<RuleValue> values) =>
        Gen.Frequency(
            (1, Gen.Constant(Array.Empty<(string, RuleValue)>())),
            (3, values.Select(v => new[] { (key, v) })));

    private sealed record Scenario(Rule[] Rules, RuleContext Context, DateOnly Date, int Seed)
    {
        /// <summary>Lo que FsCheck muestra al fallar.</summary>
        public override string ToString() =>
            $"{Date:yyyy-MM-dd} {{{string.Join(", ", Context.Values)}}}\n" + string.Join('\n', Rules.Select(r =>
                $"{r.Code} p{r.Priority} {r.Combination} {r.ValidFrom:yyyy-MM-dd}..{r.ValidTo:yyyy-MM-dd} " +
                (r.Condition is null ? "siempre" : RuleConditionJson.Write(r.Condition).ToJsonString())));
    }
}
