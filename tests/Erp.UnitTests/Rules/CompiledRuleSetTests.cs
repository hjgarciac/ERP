using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.Rules.Simulation;
using static Erp.UnitTests.Rules.RuleFixtures;

namespace Erp.UnitTests.Rules;

public sealed class CompiledRuleSetTests
{
    private const string TotalOver100 = """{"op":"gt","attribute":"document.total","value":100}""";

    private static readonly RuleContext Empty = Context();

    [Fact]
    public void Evaluation_carries_the_version_that_was_used()
    {
        var version = Version(Rule("a"));

        var evaluation = CompiledRuleSet.Compile(version).Value.Evaluate(Empty, Today).Value;

        evaluation.RuleSetId.ShouldBe(version.Id);
        evaluation.RuleSetCode.ShouldBe("sample");
        evaluation.RuleSetVersion.ShouldBe(3);
        evaluation.Date.ShouldBe(Today);
    }

    [Theory]
    [InlineData("2026-03-01", false)]
    [InlineData("2026-03-02", true)]
    [InlineData("2026-03-31", true)]
    [InlineData("2026-04-01", false)]
    public void Rule_applies_from_its_first_day_to_its_last_day_included(string date, bool applies)
    {
        var rules = Compile(Rule("a", from: new DateOnly(2026, 3, 2), to: new DateOnly(2026, 3, 31)));

        (rules.Evaluate(Empty, DateOnly.Parse(date, null)).Value.Applied.Count == 1).ShouldBe(applies);
    }

    [Fact]
    public void Rate_that_changes_on_an_exact_date_gives_each_document_its_own()
    {
        var rules = Compile(
            Rule("old", to: new DateOnly(2026, 6, 30), level: 4m),
            Rule("new", from: new DateOnly(2026, 7, 1), level: 6m));

        rules.Evaluate(Empty, new DateOnly(2026, 6, 30)).Value.Applied.Single().Outcome["level"].Number.ShouldBe(4m);
        rules.Evaluate(Empty, new DateOnly(2026, 7, 1)).Value.Applied.Single().Outcome["level"].Number.ShouldBe(6m);
    }

    [Fact]
    public void Exclusive_rule_keeps_earlier_cumulative_rules_and_stops_the_rest()
    {
        var rules = Compile(
            Rule("c", 30), Rule("b", 20, RuleCombination.Exclusive), Rule("a", 10), Rule("d", 5, RuleCombination.Exclusive, condition: Condition(TotalOver100)));

        var evaluation = rules.Evaluate(Empty, Today, explain: true).Value;

        evaluation.Applied.Select(r => r.Code).ShouldBe(["a", "b"]);
        evaluation.Trace.Select(t => (t.Code, t.Status)).ShouldBe(
            [("d", RuleStatus.NotMatched), ("a", RuleStatus.Applied), ("b", RuleStatus.Applied), ("c", RuleStatus.Excluded)]);
    }

    [Fact]
    public void Trace_tells_which_conditions_passed_and_omits_those_not_needed()
    {
        var rules = Compile(Rule("a", condition: Condition(
            """{"op":"or","conditions":[{"op":"exists","attribute":"party.region"},{"op":"gt","attribute":"document.total","value":100},{"op":"exists","attribute":"party.is_new"}]}""")));

        var trace = rules.Evaluate(Context(("document.total", RuleValue.From(101m))), Today).Value.Applied.Single().Condition!;

        trace.Passed.ShouldBeTrue();
        trace.Children.Select(c => (c.Path, c.Operator, c.Attribute, c.Passed)).ShouldBe(
            [("$.conditions[0]", "exists", "party.region", false), ("$.conditions[1]", "gt", "document.total", true)]);
    }

    [Fact]
    public void Unit_without_a_value_for_the_date_fails_instead_of_not_matching()
    {
        // Negada: si la falta de valor contara como «no se cumple», la regla se aplicaría.
        var rules = Compile(Rule("a", condition: Condition(
            """{"op":"not","condition":{"op":"gt","attribute":"document.total","value":{"units":2,"of":"REF"}}}""")));

        var result = rules.Evaluate(Context(("document.total", RuleValue.From(1m))), new DateOnly(2027, 1, 1));

        result.Error.Code.ShouldBe("rules.value_unit.not_available");
        result.Error.Args!["unit"].ShouldBe("REF");
        result.Error.Args["rule"].ShouldBe("a");
    }

    [Fact]
    public void Compile_rejects_invalid_rules_and_names_them()
    {
        Failure(Rule("a"), Rule("a")).ShouldBe(("rules.rule.code_invalid", "a"));
        Failure(Rule("a", to: new DateOnly(2025, 12, 31))).ShouldBe(("rules.rule.validity_inverted", "a"));
        Failure(Rule("a") with { Outcome = new Dictionary<string, RuleValue>() }).ShouldBe(("rules.outcome.required", "a"));
        Failure(Rule("a") with { Outcome = new Dictionary<string, RuleValue> { ["other"] = RuleValue.From(1m) } })
            .ShouldBe(("rules.outcome.not_registered", "a"));
        Failure(Rule("a", condition: Condition("""{"op":"gt","attribute":"document.total","value":{"units":2,"of":"NONE"}}""")))
            .ShouldBe(("rules.value_unit.unknown", "a"));

        static (string, object?) Failure(params Rule[] rules)
        {
            var error = CompiledRuleSet.Compile(Version(rules)).Error;
            return (error.Code, error.Args!["rule"]);
        }
    }

    [Fact]
    public void Largest_unit_threshold_does_not_overflow()
    {
        var units = ValueUnitTable.Create([new ValueUnit("BIG", DateOnly.MinValue, null, ValueUnitTable.MaxValue)]).Value;
        var condition = Condition($$$"""{"op":"lt","attribute":"document.total","value":{"units":{{{ValueUnitTable.MaxQuantity}}},"of":"BIG"}}""");
        var rules = CompiledRuleSet.Compile(Version(Rule("a", condition: condition)) with { Units = units }).Value;

        rules.Evaluate(Context(("document.total", RuleValue.From(1m))), Today).Value.Applied.Count.ShouldBe(1);
    }

    [Fact]
    public void Value_units_reject_overlaps_and_non_positive_values()
    {
        var start = new DateOnly(2026, 1, 1);
        ValueUnitTable.Create([new("U", start, null, 1m), new("U", start.AddYears(1), null, 2m)]).Error.Code.ShouldBe("rules.value_unit.overlap");
        ValueUnitTable.Create([new("U", start, start, 1m), new("U", start, start, 2m)]).Error.Code.ShouldBe("rules.value_unit.overlap");
        ValueUnitTable.Create([new("U", start, null, 0m)]).Error.Code.ShouldBe("rules.value_unit.invalid");
        ValueUnitTable.Create([new("U", start, start, 1m), new("U", start.AddDays(1), null, 2m)]).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Simulation_reports_added_removed_changed_and_reordered_rules()
    {
        var published = Compile(Rule("same", 10), Rule("gone", 20), Rule("rate", 30, level: 4m));
        var draft = Compile(Rule("rate", 5, level: 6m), Rule("same", 10), Rule("extra", 40));

        var result = RuleSimulator.Compare(draft, published, [new SimulationCase("caso", Empty, Today)]).Single();

        result.Differences.Select(d => (d.Kind, d.RuleCode)).ShouldBe(
            [(RuleDifferenceKind.OutcomeChanged, "rate"), (RuleDifferenceKind.Added, "extra"), (RuleDifferenceKind.Removed, "gone")]);
        result.Reordered.ShouldBeTrue();
        result.Changed.ShouldBeTrue();
    }

    [Fact]
    public void Simulation_of_an_equivalent_draft_reports_no_changes()
    {
        var cases = new[] { new SimulationCase("caso", Empty, Today) };

        RuleSimulator.Compare(Compile(Rule("a", level: 1.0m)), Compile(Rule("a", level: 1.00m)), cases).Single().Changed.ShouldBeFalse();
    }

    [Fact]
    public void Simulation_without_a_published_version_reports_every_applied_rule_as_added()
    {
        var result = RuleSimulator.Compare(Compile(Rule("a")), null, [new SimulationCase("caso", Empty, Today)]).Single();

        result.Published.ShouldBeNull();
        result.Differences.Single().Kind.ShouldBe(RuleDifferenceKind.Added);
    }

    [Fact]
    public void Simulation_flags_a_case_that_would_start_to_fail()
    {
        var draft = Compile(Rule("a", condition: Condition("""{"op":"gt","attribute":"document.total","value":{"units":2,"of":"REF"}}""")));
        var simulated = new SimulationCase("caso", Context(("document.total", RuleValue.From(1m))), new DateOnly(2027, 1, 1));

        var result = RuleSimulator.Compare(draft, Compile(Rule("a")), [simulated]).Single();

        result.Draft.IsFailure.ShouldBeTrue();
        result.Differences.ShouldBeEmpty();
        result.Changed.ShouldBeTrue();
    }
}
