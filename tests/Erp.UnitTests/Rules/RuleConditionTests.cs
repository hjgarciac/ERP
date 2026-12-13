using Erp.Rules;
using Erp.Rules.Conditions;
using static Erp.UnitTests.Rules.RuleFixtures;

namespace Erp.UnitTests.Rules;

public sealed class RuleConditionTests
{
    private static readonly RuleContext Sample = Context(
        ("document.total", RuleValue.From(1000.50m)),
        ("document.date", RuleValue.From(new DateOnly(2026, 3, 31))),
        ("line.category", RuleValue.From("goods")),
        ("party.is_new", RuleValue.From(true)));

    [Theory]
    [InlineData("""{"op":"eq","attribute":"document.total","value":1000.5000}""", true)]
    [InlineData("""{"op":"eq","attribute":"document.total","value":"1000.50"}""", true)]
    [InlineData("""{"op":"eq","attribute":"party.is_new","value":false}""", false)]
    [InlineData("""{"op":"neq","attribute":"line.category","value":"services"}""", true)]
    [InlineData("""{"op":"in","attribute":"line.category","values":["services","goods"]}""", true)]
    [InlineData("""{"op":"not_in","attribute":"line.category","values":["services","goods"]}""", false)]
    [InlineData("""{"op":"gt","attribute":"document.total","value":1000.50}""", false)]
    [InlineData("""{"op":"gte","attribute":"document.total","value":1000.50}""", true)]
    [InlineData("""{"op":"lt","attribute":"document.total","value":1000.50}""", false)]
    [InlineData("""{"op":"lte","attribute":"document.total","value":1000.50}""", true)]
    [InlineData("""{"op":"between","attribute":"document.date","from":"2026-01-01","to":"2026-03-31"}""", true)]
    [InlineData("""{"op":"between","attribute":"document.date","from":"2026-04-01","to":"2026-04-30"}""", false)]
    [InlineData("""{"op":"exists","attribute":"party.is_new"}""", true)]
    [InlineData("""{"op":"exists","attribute":"party.region"}""", false)]
    [InlineData("""{"op":"not","condition":{"op":"exists","attribute":"party.region"}}""", true)]
    [InlineData("""{"op":"and","conditions":[{"op":"exists","attribute":"party.is_new"},{"op":"exists","attribute":"party.region"}]}""", false)]
    [InlineData("""{"op":"or","conditions":[{"op":"exists","attribute":"party.is_new"},{"op":"exists","attribute":"party.region"}]}""", true)]
    public void Operator_gives_the_expected_result(string condition, bool expected) =>
        Matches(condition, Sample).ShouldBe(expected);

    [Theory]
    [InlineData("""{"op":"eq","attribute":"party.region","value":"north"}""")]
    [InlineData("""{"op":"neq","attribute":"party.region","value":"north"}""")]
    [InlineData("""{"op":"not_in","attribute":"party.region","values":["north"]}""")]
    public void Comparison_with_a_missing_attribute_is_false(string condition) => Matches(condition, Sample).ShouldBeFalse();

    [Theory]
    [InlineData("""{"op":"eq","attribute":"document.unknown","value":1}""", "rules.attribute.not_registered", "$")]
    [InlineData("""{"op":"exists","attribute":"document.unknown"}""", "rules.attribute.not_registered", "$")]
    [InlineData("""{"op":"and","conditions":[{"op":"exists","attribute":"party.region"},{"op":"like","attribute":"party.region","value":"n"}]}""", "rules.condition.operator_unknown", "$.conditions[1]")]
    [InlineData("""{"op":"not","condition":{"op":"gt","attribute":"line.category","value":"goods"}}""", "rules.condition.operator_not_allowed", "$.condition")]
    [InlineData("""{"op":"in","attribute":"party.is_new","values":[true]}""", "rules.condition.operator_not_allowed", "$")]
    [InlineData("""{"op":"eq","attribute":"document.total","value":"mucho"}""", "rules.value.invalid", "$")]
    [InlineData("""{"op":"eq","attribute":"document.total","value":null}""", "rules.value.invalid", "$")]
    [InlineData("""{"op":"eq","attribute":"document.date","value":"31/03/2026"}""", "rules.value.invalid", "$")]
    [InlineData("""{"op":"eq","attribute":"line.category","value":"food"}""", "rules.value.invalid", "$")]
    [InlineData("""{"op":"eq","attribute":"party.region","value":{"units":2,"of":"REF"}}""", "rules.value.invalid", "$")]
    [InlineData("""{"op":"gt","attribute":"document.total","value":{"units":-1,"of":"REF"}}""", "rules.value.invalid", "$")]
    [InlineData("""{"op":"between","attribute":"document.total","from":10,"to":9}""", "rules.condition.range_inverted", "$")]
    [InlineData("""{"op":"and","conditions":[]}""", "rules.condition.malformed", "$")]
    [InlineData("""{"op":"in","attribute":"party.region","values":[]}""", "rules.condition.malformed", "$")]
    [InlineData("""{"op":"exists","attribute":"party.region","value":1}""", "rules.condition.malformed", "$")]
    [InlineData("""{"op":"exists","op":"exists","attribute":"party.region"}""", "rules.condition.malformed", "$")]
    [InlineData("""[]""", "rules.condition.malformed", "$")]
    [InlineData("""{"op":"not","condition":7}""", "rules.condition.malformed", "$.condition")]
    public void Invalid_condition_says_what_is_wrong_and_where(string condition, string code, string path)
    {
        var read = RuleConditionJson.Read(Json(condition), Definition);

        read.IsFailure.ShouldBeTrue();
        read.Error.Code.ShouldBe(code);
        read.Error.Args!["path"].ShouldBe(path);
    }

    [Fact]
    public void Condition_deeper_than_the_limit_is_rejected()
    {
        var condition = """{"op":"exists","attribute":"party.region"}""";
        for (var depth = 1; depth < RuleConditionValidator.MaxDepth; depth++)
        {
            condition = $$"""{"op":"not","condition":{{condition}}}""";
        }

        RuleConditionJson.Read(Json(condition), Definition).IsSuccess.ShouldBeTrue();
        RuleConditionJson.Read(Json($$"""{"op":"not","condition":{{condition}}}"""), Definition).Error.Code
            .ShouldBe("rules.condition.too_complex");
    }

    [Fact]
    public void Condition_with_more_nodes_than_the_limit_is_rejected()
    {
        var leaves = string.Join(',', Enumerable.Repeat("""{"op":"exists","attribute":"party.region"}""", RuleConditionValidator.MaxNodes));

        RuleConditionJson.Read(Json($$"""{"op":"and","conditions":[{{leaves}}]}"""), Definition).Error.Code
            .ShouldBe("rules.condition.too_complex");
    }

    [Fact]
    public void Threshold_in_units_uses_the_value_of_the_evaluation_date()
    {
        const string condition = """{"op":"gte","attribute":"document.total","value":{"units":10,"of":"REF"}}""";

        // 10 unidades: 1000 en 2025 y 1105 en 2026.
        Matches(condition, Sample, new DateOnly(2025, 12, 31)).ShouldBeTrue();
        Matches(condition, Sample, new DateOnly(2026, 1, 1)).ShouldBeFalse();
    }

    [Fact]
    public void Context_rejects_unregistered_attributes_and_wrong_types()
    {
        RuleValueReader.ReadContext(Json("""{"document.unknown":1}"""), Definition).Error.ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("rules.attribute.not_registered"),
            e => e.Args!["attribute"].ShouldBe("document.unknown"));
        RuleValueReader.ReadContext(Json("""{"party.is_new":"true"}"""), Definition).Error.Code.ShouldBe("rules.value.invalid");
    }

    [Fact]
    public void Null_attribute_in_the_context_counts_as_missing() =>
        RuleValueReader.ReadContext(Json("""{"party.region":null,"document.total":5}"""), Definition).Value.Values.Keys
            .ShouldBe(["document.total"]);

    [Fact]
    public void Schema_covers_each_attribute_with_only_the_operators_of_its_type()
    {
        var alternatives = RuleConditionSchema.Create(Definition)["$defs"]!["condition"]!["oneOf"]!.AsArray()
            .Select(a => a!["properties"]!)
            .Where(p => p["attribute"]?["enum"]?.AsArray().Count == 1)
            .ToLookup(
                p => p["attribute"]!["enum"]![0]!.GetValue<string>(),
                p => p["op"]!["enum"]!.AsArray().Select(o => o!.GetValue<string>()));

        alternatives["party.is_new"].SelectMany(o => o).ShouldBe(["eq", "neq"], ignoreOrder: true);
        alternatives["party.region"].SelectMany(o => o).ShouldBe(["eq", "neq", "in", "not_in"], ignoreOrder: true);
        alternatives["document.total"].SelectMany(o => o)
            .ShouldBe(["eq", "neq", "in", "not_in", "gt", "gte", "lt", "lte", "between"], ignoreOrder: true);
    }
}
