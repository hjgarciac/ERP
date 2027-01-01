using System.Text.Json;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Domain.ValueUnits;
using Erp.Rules;
using Erp.Rules.Evaluation;
using static Erp.UnitTests.Rules.RuleFixtures;

namespace Erp.UnitTests.Rules;

/// <summary>Unidades ligadas a una tasa de cambio e importes del resultado expresados en unidades (ADR-0039).</summary>
public sealed class LinkedUnitTests
{
    private const string OverTwoUnits = """{"op":"gt","attribute":"document.total","value":{"units":2,"of":"IDX"}}""";

    private static readonly DateOnly Start = new(2026, 1, 1);
    private static readonly ValueUnit Linked = new("IDX", Start, null, 1m, new ValueUnitRate("EUR", "official"));
    private static readonly ValueUnit Fixed = new("FIX", Start, null, 100m);

    /// <summary>El de los ejemplos, con un importe que admite unidad y unidades ligadas.</summary>
    private static readonly RuleDefinition Indexed = new(
        "sample.indexed",
        Definition.Attributes,
        [new RuleField("level", RuleValueKind.Number) { UnitField = "level_unit" }, new RuleField("level_unit", RuleValueKind.Text)])
    {
        AllowsLinkedUnits = true,
    };

    [Fact]
    public void A_linked_unit_needs_its_value_and_uses_the_one_of_the_context()
    {
        var rules = Compiled(Rule("a", condition: Condition(OverTwoUnits)));
        var context = RuleContext.Create(Indexed, new Dictionary<string, RuleValue> { ["document.total"] = RuleValue.From(100m) }).Value;

        var error = rules.Evaluate(context, Today).Error;
        (error.Code, error.Args!["unit"], error.Args["rule"]).ShouldBe(("rules.value_unit.rate_missing", "IDX", "a"));
        Applied(49.99m).ShouldBe(1);
        Applied(50m).ShouldBe(0, "Dos unidades son 100: no lo supera.");

        int Applied(decimal value) => rules.Evaluate(context.WithUnitValues(new Dictionary<string, decimal> { ["IDX"] = value }), Today).Value.Applied.Count;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_non_positive_value_is_an_error(decimal value)
    {
        var rules = Compiled(Rule("a", condition: Condition(OverTwoUnits)));
        var context = RuleContext.Create(Indexed, new Dictionary<string, RuleValue> { ["document.total"] = RuleValue.From(1m) }).Value
            .WithUnitValues(new Dictionary<string, decimal> { ["IDX"] = value });

        rules.Evaluate(context, Today).Error.Code.ShouldBe("rules.value_unit.invalid");
    }

    [Fact]
    public void An_amount_of_the_outcome_is_given_multiplied_by_its_unit()
    {
        var rules = Compiled(Amount("plain", 7m, null), Amount("fixed", 7m, "FIX"), Amount("linked", 7m, "IDX"));
        var context = RuleContext.Create(Indexed, new Dictionary<string, RuleValue>()).Value
            .WithUnitValues(new Dictionary<string, decimal> { ["IDX"] = 1.5m });

        rules.Evaluate(context, Today).Value.Applied.Select(r => (r.Code, r.Outcome["level"].Number))
            .ShouldBe([("plain", 7m), ("fixed", 700m), ("linked", 10.5m)], ignoreOrder: true);
    }

    [Fact]
    public void The_unit_of_the_outcome_must_exist_and_come_with_a_valid_amount()
    {
        Failure(Amount("a", 1m, "NONE")).ShouldBe("rules.value_unit.unknown");
        Failure(Amount("a", -1m, "FIX")).ShouldBe("rules.value.invalid", "No hay importes negativos.");
        Failure(Amount("a", null, "FIX")).ShouldBe("rules.value.invalid", "Una unidad sin cantidad es un importe que falta.");

        static string Failure(Rule rule) => CompiledRuleSet.Compile(Set(rule)).Error.Code;
    }

    [Fact]
    public void Only_the_definitions_that_keep_the_value_accept_linked_units()
    {
        var rule = Rule("a", condition: Condition(OverTwoUnits));

        CompiledRuleSet.Compile(Set(rule) with { Definition = Definition }).Error.Code.ShouldBe("rules.value_unit.rate_not_supported");
        var draft = RuleSet.Create("sample", "Ejemplo", Definition).Value;
        draft.SaveRule(null, rule, null, Definition, Table).Error.Code.ShouldBe("rules.value_unit.rate_not_supported");
    }

    [Fact]
    public void Publishing_freezes_the_units_of_the_outcome_with_their_rate()
    {
        var set = RuleSet.Create("sample", "Ejemplo", Indexed).Value;
        set.SaveRule(null, Amount("a", 7m, "IDX"), null, Indexed, Table).IsSuccess.ShouldBeTrue();

        set.Publish("Alta", Guid.CreateVersion7(), Indexed, [Linked, Fixed], DateTimeOffset.UnixEpoch).IsSuccess.ShouldBeTrue();

        var version = set.ToVersion(Indexed, []).Value;
        version.Units.Find("IDX", Today).ShouldBe(Linked);
        version.Units.Contains("FIX").ShouldBeFalse("Solo se congela lo que usan las reglas.");
    }

    /// <summary>Las versiones ya publicadas y las huellas de los paquetes se comparan con lo que se escribió antes.</summary>
    [Fact]
    public void A_fixed_unit_is_written_as_before_there_were_linked_ones()
    {
        const string Before = """{"Code":"FIX","ValidFrom":"2026-01-01","ValidTo":null,"Value":100}""";

        JsonSerializer.Serialize(Fixed).ShouldBe(Before);
        JsonSerializer.Deserialize<ValueUnit>(Before).ShouldBe(Fixed);
        JsonSerializer.Deserialize<ValueUnit>(JsonSerializer.Serialize(Linked)).ShouldBe(Linked);
    }

    [Theory]
    [InlineData("", "official")]
    [InlineData("eur", "official")]
    [InlineData("EURO", "official")]
    [InlineData("EUR", "")]
    public void An_incomplete_rate_is_rejected(string currency, string rateType) =>
        ValueUnitValue.Create("IDX", Start, null, 1m, [], new ValueUnitRate(currency, rateType)).Error.Code.ShouldBe("rules.value_unit.invalid");

    [Fact]
    public void A_value_can_be_linked_and_become_fixed_again()
    {
        var unit = ValueUnitValue.Create("IDX", Start, null, 1m, [], Linked.Rate).Value;
        unit.ToValueUnit().ShouldBe(Linked);

        unit.Change(Start, null, 5m, [unit]).IsSuccess.ShouldBeTrue();
        unit.ToValueUnit().ShouldBe(new ValueUnit("IDX", Start, null, 5m));
    }

    private static ValueUnitTable Table => ValueUnitTable.Create([Linked, Fixed]).Value;

    private static RuleSetVersion Set(params Rule[] rules) => new(Guid.NewGuid(), "sample", 1, Indexed, rules, Table);

    private static CompiledRuleSet Compiled(params Rule[] rules)
    {
        var compiled = CompiledRuleSet.Compile(Set(rules));
        compiled.IsSuccess.ShouldBeTrue(compiled.IsFailure ? compiled.Error.Code : null);
        return compiled.Value;
    }

    private static Rule Amount(string code, decimal? level, string? unit)
    {
        var outcome = new Dictionary<string, RuleValue>();
        if (level is { } amount)
        {
            outcome["level"] = RuleValue.From(amount);
        }

        if (unit is not null)
        {
            outcome["level_unit"] = RuleValue.From(unit);
        }

        return Rule(code) with { Outcome = outcome };
    }
}
