using Erp.BuildingBlocks.Caching;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Contracts;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Rules.Infrastructure;

internal sealed class RuleSetCache(ITenantCache cache) : IRuleSetCache
{
    public const string Area = "rules";

    public Task InvalidateAsync(Guid tenantId) => cache.InvalidateAsync(tenantId, Area);

    public Task TryInvalidateAsync(Guid tenantId) => cache.TryInvalidateAsync(tenantId, Area);
}

/// <summary>
/// Dos cachés. En la compartida, qué versión rige: es lo único que cambia al publicar. En la memoria de cada proceso, las
/// versiones compiladas: son inmutables, así que nunca hay que invalidarlas. Va a la base en un alcance propio para no
/// mezclarse con la transacción de quien pregunta.
/// </summary>
internal sealed class RuleEvaluator(TenantScopeFactory scopes, ITenantCache shared, IMemoryCache compiled, ITenantContext tenant)
    : IRuleEvaluator
{
    private static readonly TimeSpan CurrentLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan CompiledIdleLifetime = TimeSpan.FromHours(1);

    public async Task<Result<RuleEvaluation>> EvaluateAsync(
        string code, RuleContext context, DateOnly date, CancellationToken cancellationToken)
    {
        return await CurrentIdAsync(code, cancellationToken) is { } ruleSetId
            ? await EvaluateVersionAsync(ruleSetId, context, date, cancellationToken)
            : Result.Failure<RuleEvaluation>(RuleEvaluationErrors.NotPublished);
    }

    public async Task<Result<RuleEvaluation>> EvaluateVersionAsync(
        Guid ruleSetId, RuleContext context, DateOnly date, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var rules = await CompiledAsync(ruleSetId, context.Definition, cancellationToken);
        return rules.IsSuccess ? rules.Value.Evaluate(context, date) : Result.Failure<RuleEvaluation>(rules.Error);
    }

    public async Task<Result<ValueUnit?>> FindUnitAsync(
        string code, Guid? ruleSetId, RuleDefinition definition, string unit, DateOnly date, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if ((ruleSetId ?? await CurrentIdAsync(code, cancellationToken)) is not { } version)
        {
            return Result.Failure<ValueUnit?>(RuleEvaluationErrors.NotPublished);
        }

        var rules = await CompiledAsync(version, definition, cancellationToken);
        return rules.IsSuccess ? Result.Success(rules.Value.FindUnit(unit, date)) : Result.Failure<ValueUnit?>(rules.Error);
    }

    private async Task<Guid?> CurrentIdAsync(string code, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var tenantId = CurrentTenant();
        var current = await shared.GetOrLoadAsync(
            tenantId,
            RuleSetCache.Area,
            "current:" + code,
            CurrentLifetime,
            () => scopes.ExecuteAsync(
                tenantId,
                async (services, ct) => new CurrentVersion(
                    await services.GetRequiredService<IRuleSetRepository>().FindCurrentIdAsync(code, ct)),
                cancellationToken));
        return current.RuleSetId;
    }

    private async Task<Result<CompiledRuleSet>> CompiledAsync(Guid ruleSetId, RuleDefinition definition, CancellationToken cancellationToken)
    {
        // El tenant va en la clave: con el id de otro tenant no se encuentra nada, tampoco en la memoria.
        var tenantId = CurrentTenant();
        var key = new CompiledKey(tenantId, ruleSetId);
        if (!compiled.TryGetValue<CompiledRuleSet>(key, out var rules) || rules is null)
        {
            var loaded = await LoadAsync(tenantId, ruleSetId, definition, cancellationToken);
            if (loaded.IsFailure)
            {
                return loaded;
            }

            rules = loaded.Value;
            compiled.Set(key, rules, new MemoryCacheEntryOptions { SlidingExpiration = CompiledIdleLifetime });
        }

        return rules.Definition.Key == definition.Key
            ? Result.Success(rules)
            : Result.Failure<CompiledRuleSet>(RuleEvaluationErrors.DefinitionMismatch);
    }

    private Task<Result<CompiledRuleSet>> LoadAsync(
        Guid tenantId, Guid ruleSetId, RuleDefinition definition, CancellationToken cancellationToken) =>
        scopes.ExecuteAsync(
            tenantId,
            async (services, ct) =>
            {
                var stored = await services.GetRequiredService<IRuleSetRepository>().FindAsync(ruleSetId, ct);
                if (stored is not { Status: RuleSetStatus.Published })
                {
                    return Result.Failure<CompiledRuleSet>(RuleEvaluationErrors.NotPublished);
                }

                if (stored.DefinitionKey != definition.Key)
                {
                    return Result.Failure<CompiledRuleSet>(RuleEvaluationErrors.DefinitionMismatch);
                }

                var version = stored.ToVersion(definition, []);
                return version.IsSuccess
                    ? CompiledRuleSet.Compile(version.Value)
                    : Result.Failure<CompiledRuleSet>(version.Error);
            },
            cancellationToken);

    private Guid CurrentTenant() => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    /// <param name="RuleSetId"><c>null</c> = aún no se ha publicado ninguna.</param>
    private sealed record CurrentVersion(Guid? RuleSetId);

    private readonly record struct CompiledKey(Guid TenantId, Guid RuleSetId);
}
