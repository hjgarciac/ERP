using System.Text.Json;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Contracts;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Rules;
using Erp.Rules.Conditions;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Rules;

/// <summary>Conjuntos de ejemplo: una regla que da un nivel cuando el total supera un mínimo.</summary>
internal static class RuleTestData
{
    public const string ModuleName = "sample";
    public const string Code = "sample.set";

    public static readonly DateOnly Today = new(2026, 6, 15);

    public static readonly RuleDefinition Definition = new(
        "sample.approval",
        [new RuleField("document.total", RuleValueKind.Number)],
        [new RuleField("level", RuleValueKind.Number) { Required = true }]);

    public static RuleContext Total(decimal total, RuleDefinition? definition = null) =>
        RuleContext.Create(definition ?? Definition, new Dictionary<string, RuleValue> { ["document.total"] = RuleValue.From(total) }).Value;

    /// <summary>Deja el conjunto con una sola regla: más de <paramref name="minimum"/> (en unidades o no) da <paramref name="level"/>.</summary>
    public static void SetRule(RuleSet set, decimal level, string minimum = "100", ValueUnitTable? units = null)
    {
        var condition = RuleConditionJson.Read(
            JsonSerializer.Deserialize<JsonElement>($$"""{"op":"gt","attribute":"document.total","value":{{minimum}}}"""), Definition).Value;
        var rule = new Rule(
            "a", 10, RuleCombination.Exclusive, new DateOnly(2026, 1, 1), null, condition,
            new Dictionary<string, RuleValue> { ["level"] = RuleValue.From(level) });
        set.SaveRule(set.Rules.SingleOrDefault()?.Id, rule, null, Definition, units ?? ValueUnitTable.Create([]).Value)
            .IsSuccess.ShouldBeTrue();
    }

    /// <summary>Guarda un borrador nuevo, o el siguiente si ya hay una versión publicada.</summary>
    public static async Task<(Guid Id, uint RowVersion)> SaveDraftAsync(
        IServiceProvider services, decimal level, string code = Code, CancellationToken cancellationToken = default)
    {
        var sets = services.GetRequiredService<IRuleSetRepository>();
        var draft = await sets.FindCurrentAsync(code, cancellationToken) is { } current
            ? current.NewDraft().Value
            : RuleSet.Create(code, "Conjunto de prueba", Definition).Value;
        SetRule(draft, level);
        sets.Add(draft);
        await sets.SaveChangesAsync(cancellationToken);
        return (draft.Id, sets.GetRowVersion(draft));
    }

    /// <summary>Nivel que da el conjunto a un total de 150, o el código del error.</summary>
    public static async Task<string> LevelAsync(IServiceProvider services, Guid? ruleSetId, CancellationToken cancellationToken)
    {
        var evaluator = services.GetRequiredService<IRuleEvaluator>();
        var result = ruleSetId is { } id
            ? await evaluator.EvaluateVersionAsync(id, Total(150m), Today, cancellationToken)
            : await evaluator.EvaluateAsync(Code, Total(150m), Today, cancellationToken);
        return result.IsFailure
            ? result.Error.Code
            : $"v{result.Value.RuleSetVersion}:{result.Value.Applied.Single().Outcome["level"].Number:0}";
    }
}
