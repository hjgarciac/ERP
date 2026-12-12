using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Domain;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Identity.Application.Users;

internal sealed class IdentityUsersApi(
    IUserRepository users, IIdentityProvider provider, ITenantContext tenant, IOptions<IdentityOptions> options)
    : IIdentityUsersApi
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

    public async Task<AdministratorLinkOutcome> LinkExistingAdministratorAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");
        if ((await users.ListIdsAsync(Guid.Empty, 1, cancellationToken)).Count > 0)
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
}
