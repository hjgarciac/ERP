using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Identity;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Application.Users;

/// <summary>
/// Sesiones abiertas en el proveedor de identidad. Cerrar una impide renovar el token; el access token ya emitido sirve
/// hasta que vence (minutos). Para cortar el acceso de inmediato se bloquea al usuario.
/// </summary>
internal sealed class UserSessions(
    IUserRepository users, IIdentityProvider provider, IUserContext current, ISecurityLog securityLog)
{
    public async Task<Result<IReadOnlyList<AccountSession>>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        // El repositorio solo ve usuarios del tenant actual: el de otro tenant no existe.
        if (await users.FindAsync(userId, cancellationToken) is not { } user)
        {
            return Result.Failure<IReadOnlyList<AccountSession>>(UserErrors.NotFound);
        }

        if (user.KeycloakSubject is not { } subject)
        {
            return Result.Success<IReadOnlyList<AccountSession>>([]);
        }

        try
        {
            var sessions = await provider.ListSessionsAsync(subject, cancellationToken);
            return Result.Success<IReadOnlyList<AccountSession>>([.. sessions.OrderByDescending(s => s.LastAccessAt)]);
        }
        catch (IdentityProviderException)
        {
            return Result.Failure<IReadOnlyList<AccountSession>>(IdentityErrors.ProviderUnavailable);
        }
    }

    public async Task<Result> RevokeAsync(Guid userId, string sessionId, CancellationToken cancellationToken)
    {
        if (sessionId == current.SessionId)
        {
            return Result.Failure(IdentityErrors.SessionIsCurrent);
        }

        // La Admin API cierra cualquier sesión del realm: sin comprobar que es de este usuario, un administrador podría
        // cerrar las de otro tenant.
        var sessions = await ListAsync(userId, cancellationToken);
        if (sessions.IsFailure)
        {
            return sessions;
        }

        if (sessions.Value.All(s => s.Id != sessionId))
        {
            return Result.Failure(IdentityErrors.SessionNotFound);
        }

        try
        {
            await provider.EndSessionAsync(sessionId, cancellationToken);
        }
        catch (IdentityProviderException)
        {
            return Result.Failure(IdentityErrors.ProviderUnavailable);
        }

        await LogAsync(SecurityCodes.SessionRevoked, userId, cancellationToken);
        return Result.Success();
    }

    /// <summary>Cierra todas las sesiones salvo la que hace la petición.</summary>
    public async Task<Result> RevokeAllAsync(Guid userId, CancellationToken cancellationToken)
    {
        var sessions = await ListAsync(userId, cancellationToken);
        if (sessions.IsFailure)
        {
            return sessions;
        }

        try
        {
            foreach (var session in sessions.Value.Where(s => s.Id != current.SessionId))
            {
                await provider.EndSessionAsync(session.Id, cancellationToken);
            }
        }
        catch (IdentityProviderException)
        {
            return Result.Failure(IdentityErrors.ProviderUnavailable);
        }

        await LogAsync(SecurityCodes.AllSessionsRevoked, userId, cancellationToken);
        return Result.Success();
    }

    private Task LogAsync(string code, Guid userId, CancellationToken cancellationToken) =>
        securityLog.WriteAsync(
            new SecurityEvent(
                code,
                SecurityOutcome.Succeeded,
                current.User?.Subject,
                new Dictionary<string, string?> { ["targetUserId"] = userId.ToString() }),
            cancellationToken);
}
