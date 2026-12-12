using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Application.Security;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Identity.Application.Users;

/// <summary>
/// Lleva una ficha al proveedor de identidad. No aplica "el cambio" sino el estado completo que dice la base, así que da
/// igual que los mensajes se repitan o lleguen desordenados. Cada lectura o escritura va en su propio alcance: no hay
/// transacción abierta mientras se llama al proveedor (CLAUDE.md, regla 4).
/// </summary>
public interface IUserSynchronizer
{
    Task SyncAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Cambió la política de seguridad: pide sincronizar a cada usuario del tenant con su propio mensaje. No llama al
    /// proveedor: Wolverine cancela un mensaje a los 60 s y un tenant grande no cabe en uno solo. Además, si una cuenta
    /// falla se reintenta solo esa.
    /// </summary>
    Task SyncAllAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>El usuario de una cuenta; no hace nada si no tiene ficha en el tenant.</summary>
    Task SyncBySubjectAsync(Guid tenantId, Guid subject, CancellationToken cancellationToken);
}

internal sealed partial class UserSynchronizer(
    TenantScopeFactory scopes, IIdentityProvider provider, TimeProvider clock, ILogger<UserSynchronizer> logger)
    : IUserSynchronizer
{
    internal const int BatchSize = 200;
    private const int MaxPasses = 5;

    public async Task SyncAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
    {
        if (await ReadAsync(tenantId, userId, cancellationToken) is not { } target)
        {
            return;
        }

        if (target.Subject is null)
        {
            var account = await provider.EnsureAccountAsync(target.ToNewAccount(tenantId), cancellationToken);
            if (account.IsFailure)
            {
                await FailAsync(tenantId, userId, account.Error, cancellationToken);
                return;
            }

            if (await FindIdAsync(tenantId, account.Value, cancellationToken) is { } owner && owner != userId)
            {
                await FailAsync(tenantId, userId, IdentityErrors.EmailUnavailable, cancellationToken);
                return;
            }

            await UpdateAsync(tenantId, userId, user => user.LinkAccount(account.Value), cancellationToken);
            target = target with { Subject = account.Value };
        }

        var subject = target.Subject!.Value;

        // Si la ficha cambió mientras se aplicaba, otro worker pudo escribir antes algo más nuevo que esto: se repite
        // hasta que lo último aplicado coincida con la base.
        for (var pass = 1; ; pass++)
        {
            var applied = await provider.ApplyAsync(subject, target.State, cancellationToken);
            if (applied.IsFailure)
            {
                await FailAsync(tenantId, userId, applied.Error, cancellationToken);
                return;
            }

            if (!target.State.Enabled)
            {
                await provider.EndAllSessionsAsync(subject, cancellationToken);
            }

            if (await ReadAsync(tenantId, userId, cancellationToken) is not { } latest)
            {
                return;
            }

            var settled = latest.State == target.State;
            target = latest;
            if (settled)
            {
                break;
            }

            if (pass == MaxPasses)
            {
                throw new IdentityProviderException("La ficha no deja de cambiar; se reintentará.");
            }
        }

        if (target.InvitationPending)
        {
            await provider.SendInvitationAsync(subject, target.State.MfaRequired, cancellationToken);
        }

        await UpdateAsync(
            tenantId,
            userId,
            user =>
            {
                user.MarkSynced();
                if (target.InvitationPending)
                {
                    user.MarkInvitationSent(clock.GetUtcNow());
                }
            },
            cancellationToken);
    }

    public async Task SyncAllAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var after = Guid.Empty;
        IReadOnlyList<Guid> ids;
        do
        {
            var from = after;
            ids = await scopes.ExecuteAsync(tenantId, (services, ct) => PublishBatchAsync(services, from, ct), cancellationToken);
            after = ids.Count > 0 ? ids[^1] : after;
        }
        while (ids.Count == BatchSize);
    }

    public async Task SyncBySubjectAsync(Guid tenantId, Guid subject, CancellationToken cancellationToken)
    {
        if (await FindIdAsync(tenantId, subject, cancellationToken) is { } userId)
        {
            await SyncAsync(tenantId, userId, cancellationToken);
        }
    }

    private static async Task<IReadOnlyList<Guid>> PublishBatchAsync(
        IServiceProvider services, Guid after, CancellationToken cancellationToken)
    {
        var users = services.GetRequiredService<IUserRepository>();
        var events = services.GetRequiredService<IIntegrationEventPublisher>();
        var ids = await users.ListIdsAsync(after, BatchSize, cancellationToken);
        foreach (var id in ids)
        {
            events.Publish(new UserChanged(id));
        }

        // Guarda los eventos en el outbox del shard; las fichas no cambian.
        await users.SaveChangesAsync(cancellationToken);
        return ids;
    }

    // Estos alcances admiten un tenant suspendido: si alguien quita su segundo factor mientras dura la suspensión, hay que
    // volver a pedírselo igual. Los mensajes de un tenant suspendido los rechaza antes el middleware del bus.
    private Task<Guid?> FindIdAsync(Guid tenantId, Guid subject, CancellationToken cancellationToken) =>
        scopes.ExecuteEvenIfSuspendedAsync(
            tenantId,
            async (services, ct) => (await services.GetRequiredService<IUserRepository>().FindBySubjectAsync(subject, ct))?.Id,
            cancellationToken);

    private Task<SyncTarget?> ReadAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
        scopes.ExecuteEvenIfSuspendedAsync(
            tenantId,
            async (services, ct) =>
            {
                if (await services.GetRequiredService<IUserRepository>().FindAsync(userId, ct) is not { } user)
                {
                    return null;
                }

                var policy = await services.GetRequiredService<SecurityPolicies>().GetAsync(ct);
                var roles = await services.GetRequiredService<IUserRoleReader>().GetRoleIdsAsync(userId, ct);
                return new SyncTarget(
                    user.KeycloakSubject,
                    user.Email,
                    user.FirstName,
                    user.LastName,
                    new AccountState(user.Status != UserStatus.Blocked, user.Language, policy.RequiresMfaFor(roles)),
                    user.InvitationPending);
            },
            cancellationToken);

    private async Task FailAsync(Guid tenantId, Guid userId, Error error, CancellationToken cancellationToken)
    {
        LogSyncFailed(logger, userId, tenantId, error.Code);
        await UpdateAsync(tenantId, userId, user => user.MarkSyncFailed(error.Code), cancellationToken);
    }

    private async Task UpdateAsync(Guid tenantId, Guid userId, Action<AppUser> change, CancellationToken cancellationToken) =>
        await scopes.ExecuteEvenIfSuspendedAsync<object?>(
            tenantId,
            async (services, ct) =>
            {
                var users = services.GetRequiredService<IUserRepository>();
                if (await users.FindAsync(userId, ct) is { } user)
                {
                    change(user);
                    await users.SaveChangesAsync(ct);
                }

                return null;
            },
            cancellationToken);

    [LoggerMessage(EventId = 5001, Level = LogLevel.Warning,
        Message = "No se pudo sincronizar el usuario {UserId} del tenant {TenantId} con el proveedor de identidad: {Code}.")]
    private static partial void LogSyncFailed(ILogger logger, Guid userId, Guid tenantId, string code);

    private sealed record SyncTarget(
        Guid? Subject, string Email, string FirstName, string LastName, AccountState State, bool InvitationPending)
    {
        public NewAccount ToNewAccount(Guid tenantId) => new(tenantId, Email, FirstName, LastName, State.Language);
    }
}
