using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Identity.Application.Users;

internal sealed class IdentityUsersApi(
    IUserRepository users,
    IIdentityProvider provider,
    IIntegrationEventPublisher events,
    ITenantContext tenant,
    IOptions<IdentityOptions> options,
    TimeProvider clock)
    : IIdentityUsersApi
{
    public async Task<bool> RegisterAdministratorAsync(TenantAdministrator administrator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administrator);
        if (await HasUsersAsync(cancellationToken))
        {
            return false;
        }

        var user = Require(AppUser.Register(
            administrator.Subject,
            administrator.Email,
            administrator.FirstName,
            administrator.LastName,
            DefaultPreferences(),
            isAdministrator: true));
        users.Add(user);
        await users.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<Guid> InviteAdministratorAsync(AdministratorInvitation invitation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invitation);
        var user = Require(AppUser.Invite(
            invitation.Email, invitation.FirstName, invitation.LastName, DefaultPreferences(), isAdministrator: true, clock.GetUtcNow()));
        users.Add(user);
        events.Publish(new UserInvited(user.Id));
        await users.SaveChangesAsync(cancellationToken);
        return user.Id;
    }

    public async Task<AdministratorLinkOutcome> LinkExistingAdministratorAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");
        if (await HasUsersAsync(cancellationToken))
        {
            return AdministratorLinkOutcome.AlreadyHasUsers;
        }

        var accounts = await provider.ListEnabledAccountsAsync(tenantId, cancellationToken);
        if (accounts.Count != 1)
        {
            return accounts.Count == 0 ? AdministratorLinkOutcome.NoAccount : AdministratorLinkOutcome.Ambiguous;
        }

        await RegisterAdministratorAsync(
            new TenantAdministrator(accounts[0].Subject, accounts[0].Email, accounts[0].FirstName, accounts[0].LastName),
            cancellationToken);
        return AdministratorLinkOutcome.Linked;
    }

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> subjects, CancellationToken cancellationToken) =>
        users.GetDisplayNamesAsync(subjects, cancellationToken);

    private async Task<bool> HasUsersAsync(CancellationToken cancellationToken) =>
        (await users.ListIdsAsync(Guid.Empty, 1, cancellationToken)).Count > 0;

    private UserPreferences DefaultPreferences() =>
        Require(UserPreferences.Create(options.Value.DefaultLanguage, options.Value.DefaultTimeZone));

    private static T Require<T>(Result<T> result) => result.IsSuccess ? result.Value : throw new DomainException(result.Error);
}
