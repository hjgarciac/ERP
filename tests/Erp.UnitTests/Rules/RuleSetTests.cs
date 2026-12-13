using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Domain.ValueUnits;
using Erp.Rules;
using Erp.Rules.Evaluation;
using static Erp.UnitTests.Rules.RuleFixtures;

namespace Erp.UnitTests.Rules;

public sealed class RuleSetTests
{
    private const string OverTwoUnits = """{"op":"gt","attribute":"document.total","value":{"units":2,"of":"REF"}}""";

    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid User = Guid.NewGuid();
    private static readonly ValueUnit Ref2026 = new("REF", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 100m);

    [Theory]
    [InlineData("")]
    [InlineData("Compras")]
    [InlineData("compras aprobación")]
    [InlineData("compras.")]
    public void Invalid_code_is_rejected(string code) =>
        RuleSet.Create(code, "Aprobación", Definition).Error.ShouldBe(RuleSetErrors.CodeInvalid);

    [Fact]
    public void Draft_is_validated_rule_by_rule()
    {
        var draft = NewSet();

        Save(draft, Rule("a")).IsSuccess.ShouldBeTrue();
        Save(draft, Rule("a")).Error.Code.ShouldBe("rules.rule.code_invalid");
        Save(draft, Rule("b", to: new DateOnly(2025, 1, 1))).Error.Code.ShouldBe("rules.rule.validity_inverted");
        Save(draft, Rule("b", condition: Condition("""{"op":"gt","attribute":"document.total","value":{"units":2,"of":"NONE"}}""")))
            .Error.Code.ShouldBe("rules.value_unit.unknown");
        draft.Rules.Count.ShouldBe(1);
    }

    [Fact]
    public void Rule_can_be_replaced_keeping_its_code_but_not_taking_another_ones()
    {
        var draft = NewSet();
        var first = Save(draft, Rule("a")).Value;
        Save(draft, Rule("b"));

        draft.SaveRule(first.Id, Rule("a", priority: 99), " Nota ", Definition, Units).IsSuccess.ShouldBeTrue();
        draft.SaveRule(first.Id, Rule("b"), null, Definition, Units).Error.Code.ShouldBe("rules.rule.code_invalid");
        draft.SaveRule(Guid.NewGuid(), Rule("c"), null, Definition, Units).Error.ShouldBe(RuleSetErrors.RuleNotFound);

        (first.Code, first.Priority, first.Description).ShouldBe(("a", 99, "Nota"));
    }

    [Fact]
    public void Publishing_requires_a_reason_and_at_least_one_rule()
    {
        var draft = NewSet();
        draft.Publish("Alta", User, Definition, [], Now).Error.ShouldBe(RuleSetErrors.Empty);

        Save(draft, Rule("a"));
        draft.Publish("  ", User, Definition, [], Now).Error.ShouldBe(RuleSetErrors.ReasonInvalid);
        draft.Status.ShouldBe(RuleSetStatus.Draft);
    }

    [Fact]
    public void Published_version_rejects_every_change()
    {
        var set = NewSet();
        var rule = Save(set, Rule("a")).Value;
        set.Publish("Alta", User, Definition, [], Now).IsSuccess.ShouldBeTrue();

        Save(set, Rule("b")).Error.ShouldBe(RuleSetErrors.Immutable);
        set.RemoveRule(rule.Id).Error.ShouldBe(RuleSetErrors.Immutable);
        set.Rename("Otro").Error.ShouldBe(RuleSetErrors.Immutable);
        set.Publish("Otra vez", User, Definition, [], Now).Error.ShouldBe(RuleSetErrors.Immutable);
        (set.PublishedAt, set.PublishedBy, set.PublishReason).ShouldBe((Now, User, "Alta"));
    }

    [Fact]
    public void Correcting_a_unit_after_publishing_does_not_change_the_published_version()
    {
        var set = NewSet();
        Save(set, Rule("a", condition: Condition(OverTwoUnits)));
        set.Publish("Alta", User, Definition, [Ref2026, new("OTHER", Today, null, 1m)], Now).IsSuccess.ShouldBeTrue();
        set.FrozenUnits!.ShouldNotContain("OTHER");

        // 250 supera 2 × 100; con la unidad corregida a 200 no lo haría.
        var corrected = Ref2026 with { Value = 200m };
        AppliesTo(set, corrected).ShouldBeTrue();
        AppliesTo(set.NewDraft().Value, corrected).ShouldBeFalse();

        static bool AppliesTo(RuleSet set, ValueUnit unit) =>
            CompiledRuleSet.Compile(set.ToVersion(Definition, [unit]).Value).Value
                .Evaluate(Context(("document.total", RuleValue.From(250m))), Today).Value.Applied.Count == 1;
    }

    [Fact]
    public void New_draft_copies_the_rules_with_the_next_version()
    {
        var set = NewSet();
        var original = Save(set, Rule("a", priority: 7, level: 2.50m, condition: Condition(OverTwoUnits))).Value;
        set.NewDraft().Error.ShouldBe(RuleSetErrors.NotPublished);
        set.Publish("Alta", User, Definition, [Ref2026], Now);

        var draft = set.NewDraft().Value;

        (draft.Code, draft.Version, draft.Status, draft.FrozenUnits).ShouldBe((set.Code, 2, RuleSetStatus.Draft, null));
        var copy = draft.Rules.Single();
        copy.Id.ShouldNotBe(original.Id);
        copy.RuleSetId.ShouldBe(draft.Id);
        (copy.Code, copy.Priority, copy.Condition, copy.Outcome).ShouldBe((original.Code, original.Priority, original.Condition, original.Outcome));
    }

    [Fact]
    public void Stored_rule_that_no_longer_fits_its_definition_names_the_rule()
    {
        var set = NewSet();
        Save(set, Rule("a", condition: Condition("""{"op":"exists","attribute":"party.region"}""")));
        var reduced = new RuleDefinition(Definition.Key, [.. Definition.Attributes.Where(a => a.Key != "party.region")], Definition.Outcome);

        var error = set.Publish("Alta", User, reduced, [], Now).Error;

        error.Code.ShouldBe("rules.attribute.not_registered");
        error.Args!["rule"].ShouldBe("a");
    }

    [Fact]
    public void Value_unit_rejects_overlaps_with_its_own_periods_only()
    {
        var start = new DateOnly(2026, 1, 1);
        var existing = ValueUnitValue.Create("REF", start, start.AddDays(30), 100m, []).Value;

        ValueUnitValue.Create("REF", start.AddDays(30), null, 1m, [existing]).Error.Code.ShouldBe("rules.value_unit.overlap");
        ValueUnitValue.Create("REF", start.AddDays(31), null, 1m, [existing]).IsSuccess.ShouldBeTrue();
        ValueUnitValue.Create("OTHER", start, null, 1m, [existing]).IsSuccess.ShouldBeTrue();
        existing.Change(start, null, 120m, [existing]).IsSuccess.ShouldBeTrue("No se solapa consigo mismo.");
    }

    [Fact]
    public void Value_unit_rejects_more_decimals_than_the_database_keeps() =>
        ValueUnitValue.Create("REF", Today, null, 1.123456789m, []).Error.Code.ShouldBe("rules.value_unit.invalid");

    private static RuleSet NewSet() => RuleSet.Create("purchases.approval", "Aprobación de compras", Definition).Value;

    private static Erp.SharedKernel.Results.Result<RuleSetRule> Save(RuleSet set, Rule rule) =>
        set.SaveRule(null, rule, null, Definition, Units);
}
