using System.Text.Json;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Rules.Contracts;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Domain.ValueUnits;
using Erp.Rules;
using Erp.Rules.Conditions;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Application;

/// <summary>
/// Lleva al tenant las reglas de un paquete en una sola transacción: unidades de valor, borrador y publicación. Compara lo
/// publicado con lo que se sembró la última vez, para no pisar lo que el tenant cambió.
/// </summary>
internal sealed class RuleSeeder(
    IRuleSetRepository ruleSets,
    IValueUnitRepository units,
    RuleDefinitionCatalog definitions,
    RuleSetPublisher publisher,
    IRuleSetCache cache,
    ITenantContext tenant) : IRuleSeeder
{
    public async Task<Result<RuleSeedResult>> SeedAsync(RuleSeedRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!definitions.TryGet(request.DefinitionKey, out var definition))
        {
            return Result.Failure<RuleSeedResult>(RuleSetErrors.DefinitionNotFound.With("definition", request.DefinitionKey));
        }

        var (wanted, previous) = (Read(request.Rules, definition), Read(request.PreviousRules, definition));
        if (wanted.IsFailure || previous.IsFailure)
        {
            return Result.Failure<RuleSeedResult>(wanted.IsFailure ? wanted.Error : previous.Error);
        }

        // El bloqueo de las unidades es por tenant: dos siembras a la vez (migrador y worker) van una detrás de otra.
        var seeded = await units.ExecuteExclusivelyAsync(
            ct => ApplyAsync(request, definition, wanted.Value, previous.Value, ct), cancellationToken);
        if (seeded is { IsSuccess: true, Value.Outcome: RuleSeedOutcome.Published })
        {
            // Después de confirmar: antes, otro proceso podría volver a guardar en la caché la versión vieja.
            await cache.TryInvalidateAsync(tenant.TenantId!.Value);
        }

        return seeded;
    }

    private async Task<Result<RuleSeedResult>> ApplyAsync(
        RuleSeedRequest request,
        RuleDefinition definition,
        IReadOnlyList<SeedRule> wanted,
        IReadOnlyList<SeedRule> previous,
        CancellationToken cancellationToken)
    {
        if (await ruleSets.FindDraftAsync(request.Code, cancellationToken) is not null)
        {
            return Result.Success(new RuleSeedResult(RuleSeedOutcome.DraftOpen, []));
        }

        var current = await ruleSets.FindCurrentAsync(request.Code, cancellationToken);
        if (current is not null && current.DefinitionKey != definition.Key)
        {
            return Result.Failure<RuleSeedResult>(RuleEvaluationErrors.DefinitionMismatch.With("ruleSet", request.Code));
        }

        var kept = new List<string>();
        if (await ApplyUnitsAsync(request, kept, cancellationToken) is { } unitError)
        {
            return Result.Failure<RuleSeedResult>(unitError);
        }

        var changes = Compare(current, definition, wanted, previous, kept);
        if (changes.IsFailure)
        {
            return Result.Failure<RuleSeedResult>(changes.Error);
        }

        // Cada versión lleva congelados los valores de sus unidades: si cambió uno que usa, hay que publicar otra.
        var values = (await units.ListAsync(cancellationToken)).Select(u => u.ToValueUnit()).ToList();
        if (current is not null && changes.Value is { Save.Count: 0, Remove.Count: 0 } && current.HasFrozen(definition, values))
        {
            return Result.Success(new RuleSeedResult(RuleSeedOutcome.Unchanged, kept));
        }

        var draft = current is null ? RuleSet.Create(request.Code, request.Name, definition) : current.NewDraft();
        var table = ValueUnitTable.Create(values);
        if (draft.IsFailure || table.IsFailure)
        {
            return Result.Failure<RuleSeedResult>(draft.IsFailure ? draft.Error : table.Error);
        }

        foreach (var code in changes.Value.Remove)
        {
            draft.Value.RemoveRule(draft.Value.Rules.Single(r => r.Code == code).Id);
        }

        foreach (var (rule, description) in changes.Value.Save)
        {
            var existing = draft.Value.Rules.FirstOrDefault(r => r.Code == rule.Code);
            var saved = draft.Value.SaveRule(existing?.Id, rule, description, definition, table.Value);
            if (saved.IsFailure)
            {
                return Result.Failure<RuleSeedResult>(saved.Error.With("rule", rule.Code));
            }
        }

        // Primero como borrador: la base no admite reglas nuevas en una versión ya publicada.
        ruleSets.Add(draft.Value);
        await ruleSets.SaveChangesAsync(cancellationToken);
        var published = await publisher.PublishDraftAsync(
            draft.Value, request.Reason, ruleSets.GetRowVersion(draft.Value), announce: false, cancellationToken);
        return published.IsSuccess
            ? Result.Success(new RuleSeedResult(RuleSeedOutcome.Published, kept))
            : Result.Failure<RuleSeedResult>(published.Error);
    }

    private async Task<Error?> ApplyUnitsAsync(RuleSeedRequest request, List<string> kept, CancellationToken cancellationToken)
    {
        var all = (await units.ListAsync(cancellationToken)).ToList();
        var previous = request.PreviousUnits.ToDictionary(Key);
        var wanted = request.Units.ToDictionary(Key);
        var changed = false;
        ValueUnitValue? Find((string Code, DateOnly From) key) => all.Find(u => u.Code == key.Code && u.ValidFrom == key.From);

        // En este orden, para que cerrar un periodo deje sitio al siguiente.
        foreach (var gone in request.PreviousUnits.Where(u => !wanted.ContainsKey(Key(u))))
        {
            if (Find(Key(gone)) is not { } stored)
            {
                continue;
            }

            if (stored.ToValueUnit() != gone)
            {
                kept.Add(gone.Code);
                continue;
            }

            units.Remove(stored);
            all.Remove(stored);
            changed = true;
        }

        foreach (var unit in request.Units.OrderBy(u => u.ValidFrom))
        {
            if (Find(Key(unit)) is not { } stored || stored.ToValueUnit() == unit)
            {
                continue;
            }

            if (stored.ToValueUnit() != previous.GetValueOrDefault(Key(unit)))
            {
                kept.Add(unit.Code);
                continue;
            }

            var updated = stored.Change(unit.ValidFrom, unit.ValidTo, unit.Value, all, unit.Rate);
            if (updated.IsFailure)
            {
                return updated.Error;
            }

            changed = true;
        }

        foreach (var unit in request.Units.OrderBy(u => u.ValidFrom).Where(u => Find(Key(u)) is null))
        {
            if (previous.ContainsKey(Key(unit)))
            {
                kept.Add(unit.Code);
                continue;
            }

            var created = ValueUnitValue.Create(unit.Code, unit.ValidFrom, unit.ValidTo, unit.Value, all, unit.Rate);
            if (created.IsFailure)
            {
                return created.Error;
            }

            units.Add(created.Value);
            all.Add(created.Value);
            changed = true;
        }

        if (changed)
        {
            await units.SaveChangesAsync(cancellationToken);
        }

        return null;

        static (string Code, DateOnly From) Key(ValueUnit unit) => (unit.Code, unit.ValidFrom);
    }

    private static Result<Changes> Compare(
        RuleSet? current, RuleDefinition definition, IReadOnlyList<SeedRule> wanted, IReadOnlyList<SeedRule> previous, List<string> kept)
    {
        var stored = new Dictionary<string, Rule>(StringComparer.Ordinal);
        foreach (var rule in current?.Rules ?? [])
        {
            var read = rule.ToRule(definition);
            if (read.IsFailure)
            {
                return Result.Failure<Changes>(read.Error.With("rule", rule.Code));
            }

            stored[rule.Code] = read.Value;
        }

        var seeded = previous.ToDictionary(r => r.Rule.Code, r => r.Rule, StringComparer.Ordinal);
        var codes = wanted.Select(r => r.Rule.Code).ToHashSet(StringComparer.Ordinal);
        var save = new List<SeedRule>();
        foreach (var candidate in wanted)
        {
            var code = candidate.Rule.Code;
            var (now, before) = (stored.GetValueOrDefault(code), seeded.GetValueOrDefault(code));
            if (now is not null && Same(now, candidate.Rule))
            {
                continue;
            }

            // Sin la regla pero sembrada antes: el tenant la quitó. Distinta de la sembrada: la cambió.
            var untouched = now is null ? before is null || current is null : before is not null && Same(now, before);
            if (untouched)
            {
                save.Add(candidate);
            }
            else
            {
                kept.Add(code);
            }
        }

        var remove = new List<string>();
        foreach (var before in previous.Select(r => r.Rule).Where(r => !codes.Contains(r.Code) && stored.ContainsKey(r.Code)))
        {
            (Same(stored[before.Code], before) ? remove : kept).Add(before.Code);
        }

        return Result.Success(new Changes(save, remove));
    }

    private static bool Same(Rule left, Rule right) =>
        (left.Priority, left.Combination, left.ValidFrom, left.ValidTo) == (right.Priority, right.Combination, right.ValidFrom, right.ValidTo) &&
        Text(left.Condition) == Text(right.Condition) &&
        left.Outcome.Count == right.Outcome.Count &&
        left.Outcome.All(o => right.Outcome.TryGetValue(o.Key, out var value) && value == o.Value);

    private static string? Text(RuleCondition? condition) => condition is null ? null : RuleConditionJson.Write(condition).ToJsonString();

    private static Result<IReadOnlyList<SeedRule>> Read(IReadOnlyList<SeededRule> rules, RuleDefinition definition)
    {
        var result = new List<SeedRule>(rules.Count);
        foreach (var seed in rules)
        {
            RuleCondition? condition = null;
            if (seed.Condition is { ValueKind: not JsonValueKind.Null } json)
            {
                var read = RuleConditionJson.Read(json, definition);
                if (read.IsFailure)
                {
                    return Result.Failure<IReadOnlyList<SeedRule>>(read.Error.With("rule", seed.Code));
                }

                condition = read.Value;
            }

            var outcome = RuleValueReader.ReadOutcome(seed.Outcome, definition);
            if (outcome.IsFailure)
            {
                return Result.Failure<IReadOnlyList<SeedRule>>(outcome.Error.With("rule", seed.Code));
            }

            result.Add(new SeedRule(
                new Rule(seed.Code, seed.Priority, seed.Combination, seed.ValidFrom, seed.ValidTo, condition, outcome.Value), seed.Description));
        }

        return Result.Success<IReadOnlyList<SeedRule>>(result);
    }

    private sealed record SeedRule(Rule Rule, string? Description);

    private sealed record Changes(IReadOnlyList<SeedRule> Save, IReadOnlyList<string> Remove);
}
