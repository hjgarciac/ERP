using System.Text.Json;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Rules;
using Erp.Rules.Conditions;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Application;

/// <summary>Regla tal como llega de quien edita; aún sin validar.</summary>
/// <param name="Condition"><c>null</c> = se cumple siempre.</param>
internal sealed record RuleInput(
    string Code,
    string? Description,
    int Priority,
    RuleCombination Combination,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    JsonElement? Condition,
    JsonElement Outcome);

/// <summary>Edición de borradores. Toda edición exige la versión de fila que vio quien edita.</summary>
internal sealed class RuleSetEditor(IRuleSetRepository ruleSets, IValueUnitRepository units, RuleDefinitionCatalog definitions)
{
    public async Task<Result<RuleSet>> CreateAsync(string code, string name, string definitionKey, CancellationToken cancellationToken)
    {
        if (!definitions.TryGet(definitionKey, out var definition))
        {
            return Result.Failure<RuleSet>(RuleSetErrors.DefinitionNotFound);
        }

        var created = RuleSet.Create(code, name, definition);
        if (created.IsSuccess)
        {
            ruleSets.Add(created.Value);
            await ruleSets.SaveChangesAsync(cancellationToken);
        }

        return created;
    }

    /// <summary>Borrador de la versión siguiente a la que rige.</summary>
    public async Task<Result<RuleSet>> CreateDraftAsync(string code, CancellationToken cancellationToken)
    {
        if (await ruleSets.FindCurrentAsync(code, cancellationToken) is not { } current)
        {
            return Result.Failure<RuleSet>(
                await ruleSets.FindDraftAsync(code, cancellationToken) is null ? RuleSetErrors.NotFound : RuleSetErrors.AlreadyExists);
        }

        var draft = current.NewDraft();
        if (draft.IsSuccess)
        {
            ruleSets.Add(draft.Value);
            await ruleSets.SaveChangesAsync(cancellationToken);
        }

        return draft;
    }

    public Task<Result<RuleSet>> RenameAsync(Guid ruleSetId, string name, uint rowVersion, CancellationToken cancellationToken) =>
        EditAsync(ruleSetId, rowVersion, (draft, _) => Task.FromResult(draft.Rename(name)), cancellationToken);

    public Task<Result<RuleSet>> DiscardAsync(Guid ruleSetId, uint rowVersion, CancellationToken cancellationToken) =>
        EditAsync(
            ruleSetId,
            rowVersion,
            (draft, _) =>
            {
                if (draft.Status != RuleSetStatus.Draft)
                {
                    return Task.FromResult(Result.Failure(RuleSetErrors.Immutable));
                }

                ruleSets.Remove(draft);
                return Task.FromResult(Result.Success());
            },
            cancellationToken);

    /// <summary>Añade una regla al borrador, o reemplaza la que se indique.</summary>
    /// <param name="ruleSetId">Borrador.</param>
    /// <param name="ruleId">Regla a reemplazar; <c>null</c> = nueva.</param>
    /// <param name="input">Contenido.</param>
    /// <param name="rowVersion">La que vio quien edita.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public Task<Result<RuleSet>> SaveRuleAsync(
        Guid ruleSetId, Guid? ruleId, RuleInput input, uint rowVersion, CancellationToken cancellationToken) =>
        EditAsync(
            ruleSetId,
            rowVersion,
            async (draft, ct) =>
            {
                if (!definitions.TryGet(draft.DefinitionKey, out var definition))
                {
                    return Result.Failure(RuleSetErrors.DefinitionNotFound);
                }

                RuleCondition? condition = null;
                if (input.Condition is { ValueKind: not JsonValueKind.Null } json)
                {
                    var read = RuleConditionJson.Read(json, definition);
                    if (read.IsFailure)
                    {
                        return Result.Failure(read.Error);
                    }

                    condition = read.Value;
                }

                var outcome = RuleValueReader.ReadOutcome(input.Outcome, definition);
                if (outcome.IsFailure)
                {
                    return Result.Failure(outcome.Error);
                }

                var table = ValueUnitTable.Create((await units.ListAsync(ct)).Select(u => u.ToValueUnit()));
                return table.IsFailure
                    ? Result.Failure(table.Error)
                    : draft.SaveRule(
                        ruleId,
                        new Rule(input.Code, input.Priority, input.Combination, input.ValidFrom, input.ValidTo, condition, outcome.Value),
                        input.Description,
                        definition,
                        table.Value);
            },
            cancellationToken);

    public Task<Result<RuleSet>> RemoveRuleAsync(Guid ruleSetId, Guid ruleId, uint rowVersion, CancellationToken cancellationToken) =>
        EditAsync(ruleSetId, rowVersion, (draft, _) => Task.FromResult(draft.RemoveRule(ruleId)), cancellationToken);

    private Task<Result<RuleSet>> EditAsync(
        Guid ruleSetId, uint rowVersion, Func<RuleSet, CancellationToken, Task<Result>> edit, CancellationToken cancellationToken) =>
        ruleSets.ExecuteInTransactionAsync(
            async ct =>
            {
                if (await ruleSets.FindAsync(ruleSetId, ct) is not { } draft)
                {
                    return Result.Failure<RuleSet>(RuleSetErrors.NotFound);
                }

                var result = await edit(draft, ct);
                if (result.IsFailure)
                {
                    return Result.Failure<RuleSet>(result.Error);
                }

                ruleSets.ExpectRowVersion(draft, rowVersion);
                await ruleSets.SaveChangesAsync(ct);
                return Result.Success(draft);
            },
            cancellationToken);
}
