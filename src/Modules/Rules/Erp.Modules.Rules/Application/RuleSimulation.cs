using System.Text.Json;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.Rules.Simulation;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Application;

/// <param name="UnitValues">Valor supuesto de las unidades ligadas a una tasa: la simulación no consulta tasas.</param>
internal sealed record SimulationInput(
    string Name, DateOnly Date, JsonElement Context, IReadOnlyDictionary<string, decimal>? UnitValues = null);

/// <param name="PublishedVersion">Versión con la que se comparó; <c>null</c> si nunca se ha publicado.</param>
internal sealed record SimulationReport(int? PublishedVersion, IReadOnlyList<SimulationResult> Cases);

/// <summary>Prueba una versión contra la que rige, sin guardar nada. Un borrador usa las unidades actuales.</summary>
internal sealed class RuleSimulation(IRuleSetRepository ruleSets, IValueUnitRepository units, RuleDefinitionCatalog definitions)
{
    public const int MaxCases = 100;

    public async Task<Result<SimulationReport>> RunAsync(
        Guid ruleSetId, IReadOnlyList<SimulationInput> inputs, CancellationToken cancellationToken)
    {
        if (await ruleSets.FindAsync(ruleSetId, cancellationToken) is not { } candidate)
        {
            return Result.Failure<SimulationReport>(RuleSetErrors.NotFound);
        }

        if (!definitions.TryGet(candidate.DefinitionKey, out var definition))
        {
            return Result.Failure<SimulationReport>(RuleSetErrors.DefinitionNotFound);
        }

        var cases = new List<SimulationCase>(inputs.Count);
        foreach (var input in inputs)
        {
            var context = RuleValueReader.ReadContext(input.Context, definition);
            if (context.IsFailure)
            {
                return Result.Failure<SimulationReport>(context.Error.With("case", input.Name));
            }

            cases.Add(new SimulationCase(input.Name, input.UnitValues is { } values ? context.Value.WithUnitValues(values) : context.Value, input.Date));
        }

        var current = (await units.ListAsync(cancellationToken)).Select(u => u.ToValueUnit()).ToList();
        var draft = Compile(candidate, definition, current);
        if (draft.IsFailure)
        {
            return Result.Failure<SimulationReport>(draft.Error);
        }

        CompiledRuleSet? published = null;
        if (await ruleSets.FindCurrentAsync(candidate.Code, cancellationToken) is { } inForce)
        {
            var compiled = Compile(inForce, definition, current);
            if (compiled.IsFailure)
            {
                return Result.Failure<SimulationReport>(compiled.Error);
            }

            published = compiled.Value;
        }

        return Result.Success(new SimulationReport(published?.Version, RuleSimulator.Compare(draft.Value, published, cases)));
    }

    private static Result<CompiledRuleSet> Compile(RuleSet ruleSet, RuleDefinition definition, IReadOnlyCollection<ValueUnit> units)
    {
        var version = ruleSet.ToVersion(definition, units);
        return version.IsSuccess ? CompiledRuleSet.Compile(version.Value) : Result.Failure<CompiledRuleSet>(version.Error);
    }
}
