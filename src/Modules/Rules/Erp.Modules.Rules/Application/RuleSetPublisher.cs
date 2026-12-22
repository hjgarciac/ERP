using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Rules.Contracts;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Application;

/// <summary>Publica borradores: desde ese momento todos los procesos evalúan con la versión nueva, sin reiniciar.</summary>
internal sealed class RuleSetPublisher(
    IRuleSetRepository ruleSets,
    IValueUnitRepository units,
    RuleDefinitionCatalog definitions,
    IIntegrationEventPublisher events,
    IRuleSetCache cache,
    ICurrentUser user,
    ITenantContext tenant,
    TimeProvider clock)
{
    /// <summary>Publica el borrador y avisa al resto de procesos.</summary>
    /// <param name="ruleSetId">Borrador.</param>
    /// <param name="reason">Motivo del cambio; queda en la versión y en la auditoría.</param>
    /// <param name="rowVersion">La que vio quien publica: si alguien editó después, no se publica.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<RuleSet>> PublishAsync(
        Guid ruleSetId, string reason, uint rowVersion, CancellationToken cancellationToken)
    {
        var published = await ruleSets.ExecuteInTransactionAsync(
            async ct =>
            {
                return await ruleSets.FindAsync(ruleSetId, ct) is { } draft
                    ? await PublishDraftAsync(draft, reason, rowVersion, announce: true, ct)
                    : Result.Failure<RuleSet>(RuleSetErrors.NotFound);
            },
            cancellationToken);
        if (published.IsSuccess)
        {
            // Para que rija ya; si no se puede, lo hace el worker al recibir el evento.
            await cache.TryInvalidateAsync(tenant.TenantId!.Value);
        }

        return published;
    }

    /// <summary>
    /// Publica dentro de la transacción de quien llama, que debe invalidar la caché DESPUÉS de confirmarla.
    /// </summary>
    /// <param name="draft">Borrador ya guardado.</param>
    /// <param name="reason">Motivo.</param>
    /// <param name="rowVersion">La que vio quien publica.</param>
    /// <param name="announce">Publicar el evento; <c>false</c> en procesos sin mensajería (el migrador).</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<RuleSet>> PublishDraftAsync(RuleSet draft, string reason, uint rowVersion, bool announce, CancellationToken cancellationToken)
    {
        if (!definitions.TryGet(draft.DefinitionKey, out var definition))
        {
            return Result.Failure<RuleSet>(RuleSetErrors.DefinitionNotFound);
        }

        var values = (await units.ListAsync(cancellationToken)).Select(u => u.ToValueUnit()).ToList();
        var result = draft.Publish(reason, user.UserId, definition, values, clock.GetUtcNow());
        if (result.IsFailure)
        {
            return Result.Failure<RuleSet>(result.Error);
        }

        ruleSets.ExpectRowVersion(draft, rowVersion);
        if (announce)
        {
            events.Publish(new RuleSetPublished(draft.Id, draft.Code, draft.Version));
        }

        await ruleSets.SaveChangesAsync(cancellationToken);
        return Result.Success(draft);
    }
}
