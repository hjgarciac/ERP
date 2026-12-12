using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Messaging;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Application.Users;

internal sealed record InviteUserCommand(
    string? Email, string? FirstName, string? LastName, string? Language, string? TimeZone, bool IsAdministrator);

/// <summary>
/// Altas y cambios de estado de los usuarios del tenant. Solo escribe en la base: cada cambio publica un evento por el
/// outbox y <see cref="UserSynchronizer"/> lo lleva al proveedor de identidad desde el worker.
/// </summary>
internal sealed class UserAdministration(
    IUserRepository users,
    IIntegrationEventPublisher events,
    IUserContext current,
    ISecurityLog securityLog,
    IUserAccessCache accessCache,
    TimeProvider clock)
{
    public async Task<Result<AppUser>> InviteAsync(InviteUserCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        // El permiso de invitar no basta para crear a alguien con más permisos que quien invita.
        if (command.IsAdministrator && current.User is not { IsAdministrator: true })
        {
            return Result.Failure<AppUser>(UserErrors.AdministratorRequired);
        }

        // Lo habitual es que quien invita comparta idioma y zona horaria con el invitado, que luego puede cambiarlos.
        var preferences = UserPreferences.Create(command.Language ?? current.User?.Language, command.TimeZone ?? current.User?.TimeZone);
        if (preferences.IsFailure)
        {
            return Result.Failure<AppUser>(preferences.Error);
        }

        var invited = AppUser.Invite(
            command.Email, command.FirstName, command.LastName, preferences.Value, command.IsAdministrator, clock.GetUtcNow());
        if (invited.IsFailure)
        {
            return invited;
        }

        var user = invited.Value;
        if (await users.EmailExistsAsync(user.Email, cancellationToken))
        {
            return Result.Failure<AppUser>(UserErrors.EmailTaken);
        }

        users.Add(user);
        events.Publish(new UserInvited(user.Id));
        await users.SaveChangesAsync(cancellationToken);
        await LogAsync(SecurityCodes.UserInvited, user);
        return invited;
    }

    public async Task<Result<AppUser>> ResendInvitationAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (await users.FindAsync(userId, cancellationToken) is not { } user)
        {
            return Result.Failure<AppUser>(UserErrors.NotFound);
        }

        var requested = user.RequestInvitation(clock.GetUtcNow());
        if (requested.IsFailure)
        {
            return Result.Failure<AppUser>(requested.Error);
        }

        events.Publish(new UserInvited(user.Id));
        await users.SaveChangesAsync(cancellationToken);
        await LogAsync(SecurityCodes.InvitationResent, user);
        return Result.Success(user);
    }

    public async Task<Result<AppUser>> BlockAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == current.User?.Id)
        {
            return Result.Failure<AppUser>(UserErrors.CannotBlockSelf);
        }

        var blocked = await users.ExecuteInTransactionAsync(
            async ct =>
            {
                // Primero el bloqueo de filas y después la lectura: así se ve el estado que dejó otra petición simultánea.
                var administrators = await users.LockActiveAdministratorsAsync(ct);
                if (await users.FindAsync(userId, ct) is not { } user)
                {
                    return Result.Failure<AppUser>(UserErrors.NotFound);
                }

                if (administrators.Count == 1 && administrators[0] == userId)
                {
                    return Result.Failure<AppUser>(UserErrors.LastAdministrator);
                }

                var result = user.Block(clock.GetUtcNow());
                if (result.IsFailure)
                {
                    return Result.Failure<AppUser>(result.Error);
                }

                events.Publish(new UserChanged(user.Id));
                await users.SaveChangesAsync(ct);
                return Result.Success(user);
            },
            cancellationToken);
        return blocked.IsFailure ? blocked : await CompleteAsync(blocked.Value, SecurityCodes.UserBlocked);
    }

    public async Task<Result<AppUser>> ActivateAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (await users.FindAsync(userId, cancellationToken) is not { } user)
        {
            return Result.Failure<AppUser>(UserErrors.NotFound);
        }

        var result = user.Activate();
        if (result.IsFailure)
        {
            return Result.Failure<AppUser>(result.Error);
        }

        events.Publish(new UserChanged(user.Id));
        await users.SaveChangesAsync(cancellationToken);
        return await CompleteAsync(user, SecurityCodes.UserActivated);
    }

    private async Task<Result<AppUser>> CompleteAsync(AppUser user, string code)
    {
        if (user.KeycloakSubject is { } subject)
        {
            accessCache.Invalidate(subject);
        }

        await LogAsync(code, user);
        return Result.Success(user);
    }

    private Task LogAsync(string code, AppUser user) =>
        securityLog.WriteAsync(
            new SecurityEvent(
                code,
                SecurityOutcome.Succeeded,
                current.User?.Subject,
                new Dictionary<string, string?> { ["targetUserId"] = user.Id.ToString() }));
}
