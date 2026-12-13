using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.Rules;
using Erp.Rules.Conditions;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Domain.RuleSets;

/// <summary>Regla guardada. Solo la cambia su <see cref="RuleSet"/>, que la valida antes.</summary>
public sealed class RuleSetRule : TenantOwnedEntity<Guid>
{
    internal RuleSetRule(Guid id, Guid ruleSetId)
        : base(id) => RuleSetId = ruleSetId;

    public Guid RuleSetId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public int Priority { get; private set; }

    public RuleCombination Combination { get; private set; } = RuleCombination.Cumulative;

    public DateOnly ValidFrom { get; private set; }

    /// <summary>Último día, incluido; <c>null</c> = sin fin.</summary>
    public DateOnly? ValidTo { get; private set; }

    /// <summary>JSON de <see cref="RuleConditionJson"/>; <c>null</c> = se cumple siempre.</summary>
    public string? Condition { get; private set; }

    /// <summary>JSON con los campos del resultado.</summary>
    public string Outcome { get; private set; } = "{}";

    /// <summary>Falla si la definición ya no admite lo que se guardó.</summary>
    public Result<Rule> ToRule(RuleDefinition definition)
    {
        RuleCondition? condition = null;
        if (Condition is not null)
        {
            var read = RuleConditionJson.Read(Parse(Condition), definition);
            if (read.IsFailure)
            {
                return Result.Failure<Rule>(read.Error);
            }

            condition = read.Value;
        }

        var outcome = RuleValueReader.ReadOutcome(Parse(Outcome), definition);
        return outcome.IsSuccess
            ? Result.Success(new Rule(Code, Priority, Combination, ValidFrom, ValidTo, condition, outcome.Value))
            : Result.Failure<Rule>(outcome.Error);
    }

    internal void Set(Rule rule, string? description)
    {
        Code = rule.Code;
        Description = description;
        Priority = rule.Priority;
        Combination = rule.Combination;
        ValidFrom = rule.ValidFrom;
        ValidTo = rule.ValidTo;
        Condition = rule.Condition is null ? null : RuleConditionJson.Write(rule.Condition).ToJsonString();
        Outcome = new JsonObject(
            rule.Outcome.Select(v => KeyValuePair.Create<string, JsonNode?>(v.Key, RuleConditionJson.WriteValue(v.Value)))).ToJsonString();
    }

    internal RuleSetRule CopyTo(Guid ruleSetId) => new(Guid.CreateVersion7(), ruleSetId)
    {
        Code = Code,
        Description = Description,
        Priority = Priority,
        Combination = Combination,
        ValidFrom = ValidFrom,
        ValidTo = ValidTo,
        Condition = Condition,
        Outcome = Outcome,
    };

    private static JsonElement Parse(string json) => JsonSerializer.Deserialize<JsonElement>(json);
}
