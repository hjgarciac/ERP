using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Roles;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Application.Access;

internal sealed record RoleContent(
    string? Name, string? Description, IReadOnlyCollection<string> Permissions, IReadOnlyDictionary<string, LimitValue> Limits);

/// <summary>Altas, cambios y bajas de los roles del tenant.</summary>
internal sealed class RoleAdministration(
    IRoleRepository roles,
    AccessDelegation delegation,
    PermissionCatalog permissions,
    LimitCatalog limits,
    IIntegrationEventPublisher events,
    IEffectiveAccessCache cache,
    ISecurityLog securityLog,
    ITenantContext tenant)
{
    public async Task<Result<Role>> CreateAsync(RoleContent content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (await ValidateAsync(content, null, cancellationToken) is { } error)
        {
            return Result.Failure<Role>(error);
        }

        var created = Role.Create(content.Name, content.Description, content.Permissions, content.Limits);
        if (created.IsFailure)
        {
            return created;
        }

        roles.Add(created.Value);
        await roles.SaveChangesAsync(cancellationToken);
        await LogAsync(SecurityCodes.RoleCreated, created.Value);
        return created;
    }

    public async Task<Result<Role>> UpdateAsync(Guid roleId, RoleContent content, uint version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (PredefinedRoles.FindKey(roleId) is not null)
        {
            return Result.Failure<Role>(RoleErrors.Predefined);
        }

        if (await roles.FindAsync(roleId, cancellationToken) is not { } role)
        {
            return Result.Failure<Role>(RoleErrors.NotFound);
        }

        if (await ValidateAsync(content, roleId, cancellationToken) is { } error)
        {
            return Result.Failure<Role>(error);
        }

        roles.ExpectVersion(role, version);
        var updated = role.Update(content.Name, content.Description, content.Permissions, content.Limits);
        if (updated.IsFailure)
        {
            return Result.Failure<Role>(updated.Error);
        }

        await SaveAsync(cancellationToken);
        await LogAsync(SecurityCodes.RoleChanged, role);
        return Result.Success(role);
    }

    public async Task<Result> DeleteAsync(Guid roleId, CancellationToken cancellationToken)
    {
        if (PredefinedRoles.FindKey(roleId) is not null)
        {
            return Result.Failure(RoleErrors.Predefined);
        }

        if (await roles.FindAsync(roleId, cancellationToken) is not { } role)
        {
            return Result.Failure(RoleErrors.NotFound);
        }

        roles.Remove(role);
        await SaveAsync(cancellationToken);
        await LogAsync(SecurityCodes.RoleDeleted, role);
        return Result.Success();
    }

    private async Task<Error?> ValidateAsync(RoleContent content, Guid? roleId, CancellationToken cancellationToken)
    {
        if (content.Permissions.Any(p => !permissions.TryGet(p, out _)))
        {
            return RoleErrors.PermissionUnknown;
        }

        if (content.Limits.Any(l => limits.Find(l.Key) is not { } definition || !definition.IsValid(l.Value)))
        {
            return RoleErrors.LimitInvalid;
        }

        var own = await delegation.GetOwnAccessAsync(cancellationToken);
        if (!own.IsAdministrator && own.Roles.Any(r => r.RoleId == roleId))
        {
            return RoleErrors.OwnAccess;
        }

        // Como si se asignara en todo el tenant: quien lo asigne después puede hacerlo sin alcance.
        var granted = new AssignedRole(Guid.Empty, null, null, [.. content.Permissions], content.Limits);
        if (!await delegation.CoversAsync(own, granted, cancellationToken))
        {
            return RoleErrors.ExceedsOwnAccess;
        }

        return content.Name is { } name && await roles.NameExistsAsync(name.Trim(), roleId, cancellationToken)
            ? RoleErrors.NameTaken
            : null;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        events.Publish(new RolesChanged());
        await roles.SaveChangesAsync(cancellationToken);
        await cache.TryInvalidateAsync(tenant.TenantId!.Value);
    }

    private Task LogAsync(string code, Role role) =>
        securityLog.WriteAsync(
            new SecurityEvent(
                code,
                SecurityOutcome.Succeeded,
                delegation.User.Subject,
                new Dictionary<string, string?> { ["roleId"] = role.Id.ToString(), ["name"] = role.Name }));
}
