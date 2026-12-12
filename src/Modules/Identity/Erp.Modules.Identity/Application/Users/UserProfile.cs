using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Messaging;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Application.Users;

/// <summary>Lo que cada usuario cambia de sí mismo.</summary>
internal sealed class UserProfile(
    IUserRepository users, IIntegrationEventPublisher events, IUserContext current, IUserAccessCache accessCache)
{
    public async Task<Result<AppUser>> ChangePreferencesAsync(string? language, string? timeZone, CancellationToken cancellationToken)
    {
        var preferences = UserPreferences.Create(language, timeZone);
        if (preferences.IsFailure)
        {
            return Result.Failure<AppUser>(preferences.Error);
        }

        if (current.User is not { } me || await users.FindAsync(me.Id, cancellationToken) is not { } user)
        {
            return Result.Failure<AppUser>(UserErrors.NotFound);
        }

        user.ChangePreferences(preferences.Value);
        // El idioma también es el de las pantallas y correos del proveedor de identidad.
        events.Publish(new UserChanged(user.Id));
        await users.SaveChangesAsync(cancellationToken);
        accessCache.Invalidate(me.Subject);
        return Result.Success(user);
    }
}
