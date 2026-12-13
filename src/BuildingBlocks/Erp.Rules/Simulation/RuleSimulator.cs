using Erp.Rules.Evaluation;
using Erp.SharedKernel.Results;

namespace Erp.Rules.Simulation;

/// <summary>Documento de ejemplo.</summary>
/// <param name="Name">Cómo lo llama quien simula.</param>
/// <param name="Context">Datos.</param>
/// <param name="Date">Fecha de evaluación.</param>
public sealed record SimulationCase(string Name, RuleContext Context, DateOnly Date);

public enum RuleDifferenceKind
{
    /// <summary>Solo se aplica con el borrador.</summary>
    Added = 1,

    /// <summary>Solo se aplicaba con la versión publicada.</summary>
    Removed = 2,

    /// <summary>Se aplica en las dos con distinto resultado.</summary>
    OutcomeChanged = 3,
}

/// <summary>Regla que cambia entre la versión publicada y el borrador.</summary>
/// <param name="Kind">Tipo de diferencia.</param>
/// <param name="RuleCode">Regla.</param>
/// <param name="Before">Resultado con la versión publicada.</param>
/// <param name="After">Resultado con el borrador.</param>
public sealed record RuleDifference(
    RuleDifferenceKind Kind,
    string RuleCode,
    IReadOnlyDictionary<string, RuleValue>? Before,
    IReadOnlyDictionary<string, RuleValue>? After);

/// <summary>Un caso evaluado con las dos versiones.</summary>
/// <param name="Case">Caso.</param>
/// <param name="Published">Con la versión publicada; <c>null</c> si nunca se ha publicado.</param>
/// <param name="Draft">Con el borrador, explicado regla por regla.</param>
/// <param name="Differences">Reglas que cambian; vacío si alguna de las dos evaluaciones falla.</param>
/// <param name="Reordered">Las reglas comunes se aplican en otro orden.</param>
/// <param name="Changed">Publicar el borrador cambiaría este caso, también si pasa a fallar o deja de hacerlo.</param>
public sealed record SimulationResult(
    SimulationCase Case,
    Result<RuleEvaluation>? Published,
    Result<RuleEvaluation> Draft,
    IReadOnlyList<RuleDifference> Differences,
    bool Reordered,
    bool Changed);

/// <summary>Evalúa los mismos casos con el borrador y con la versión publicada y dice en qué se diferencian.</summary>
public static class RuleSimulator
{
    public static IReadOnlyList<SimulationResult> Compare(
        CompiledRuleSet draft, CompiledRuleSet? published, IReadOnlyList<SimulationCase> cases)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(cases);
        return [.. cases.Select(c => Compare(draft, published, c))];
    }

    private static SimulationResult Compare(CompiledRuleSet draft, CompiledRuleSet? published, SimulationCase simulated)
    {
        var before = published?.Evaluate(simulated.Context, simulated.Date, explain: true);
        var after = draft.Evaluate(simulated.Context, simulated.Date, explain: true);
        if (after.IsFailure || before is { IsFailure: true })
        {
            // Compara también los datos del error: puede faltar otra unidad o fallar otra regla.
            var changed = before is null || before.IsSuccess || after.IsSuccess || !SameFailure(before.Error, after.Error);
            return new SimulationResult(simulated, before, after, [], Reordered: false, changed);
        }

        var beforeRules = before?.Value.Applied ?? [];
        var afterRules = after.Value.Applied;
        var differences = Differences(beforeRules, afterRules).ToList();
        var reordered = !Common(beforeRules, afterRules).SequenceEqual(Common(afterRules, beforeRules), StringComparer.Ordinal);
        return new SimulationResult(simulated, before, after, differences, reordered, differences.Count > 0 || reordered);
    }

    private static IEnumerable<RuleDifference> Differences(IReadOnlyList<AppliedRule> before, IReadOnlyList<AppliedRule> after)
    {
        var previous = before.ToDictionary(r => r.Code, r => r.Outcome, StringComparer.Ordinal);
        foreach (var rule in after)
        {
            if (!previous.Remove(rule.Code, out var outcome))
            {
                yield return new RuleDifference(RuleDifferenceKind.Added, rule.Code, null, rule.Outcome);
            }
            else if (!SameOutcome(outcome, rule.Outcome))
            {
                yield return new RuleDifference(RuleDifferenceKind.OutcomeChanged, rule.Code, outcome, rule.Outcome);
            }
        }

        foreach (var rule in before.Where(r => previous.ContainsKey(r.Code)))
        {
            yield return new RuleDifference(RuleDifferenceKind.Removed, rule.Code, rule.Outcome, null);
        }
    }

    private static bool SameOutcome(IReadOnlyDictionary<string, RuleValue> a, IReadOnlyDictionary<string, RuleValue> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var other) && other == p.Value);

    private static bool SameFailure(Error a, Error b) =>
        a.Code == b.Code && (a.Args ?? new Dictionary<string, object?>()).All(
            p => b.Args is not null && b.Args.TryGetValue(p.Key, out var other) && Equals(other, p.Value));

    private static IEnumerable<string> Common(IReadOnlyList<AppliedRule> rules, IReadOnlyList<AppliedRule> others) =>
        rules.Select(r => r.Code).Where(code => others.Any(o => o.Code == code));
}
