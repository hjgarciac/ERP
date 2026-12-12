using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Domain;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Identity.Application.Users;

internal sealed class IdentityUsersApi(IUserRepository users, IOptions<IdentityOptions> options) : IIdentityUsersApi
{
    public async Task<Guid> RegisterAdministratorAsync(TenantAdministrator administrator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administrator);
        if (await users.FindBySubjectAsync(administrator.Subject, cancellationToken) is { } existing)
        {
            return existing.Id;
        }

        var preferences = UserPreferences.Create(options.Value.DefaultLanguage, options.Value.DefaultTimeZone);
        if (preferences.IsFailure)
        {
            throw new DomainException(preferences.Error);
        }

        var registered = AppUser.Register(
            administrator.Subject,
            administrator.Email,
            administrator.FirstName,
            administrator.LastName,
            preferences.Value,
            isAdministrator: true);
        if (registered.IsFailure)
        {
            throw new DomainException(registered.Error);
        }

        users.Add(registered.Value);
        await users.SaveChangesAsync(cancellationToken);
        return registered.Value.Id;
    }
}
