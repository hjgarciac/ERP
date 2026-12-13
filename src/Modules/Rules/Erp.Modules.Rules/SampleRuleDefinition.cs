using Erp.Rules;

namespace Erp.Modules.Rules;

/// <summary>
/// Tipo de reglas de ejemplo, para probar el editor y el simulador sin otro módulo que las declare. Solo en desarrollo
/// (<c>appsettings.Development.json</c>): nadie calcula con él.
/// </summary>
internal static class SampleRuleDefinition
{
    public const string SettingKey = "Rules:SampleDefinition";

    public static readonly RuleDefinition Definition = new(
        "rules.sample",
        [
            new RuleField("document.total", RuleValueKind.Number),
            new RuleField("document.date", RuleValueKind.Date),
            new RuleField("line.category", RuleValueKind.Text),
            new RuleField("party.kind", RuleValueKind.Text) { Options = ["company", "person"] },
            new RuleField("party.is_new", RuleValueKind.Boolean),
        ],
        [
            new RuleField("percent", RuleValueKind.Number) { Required = true },
            new RuleField("needs_approval", RuleValueKind.Boolean),
            new RuleField("note", RuleValueKind.Text),
        ]);
}
