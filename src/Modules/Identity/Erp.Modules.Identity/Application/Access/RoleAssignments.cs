using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Application.Access;

/// <param name="Id">El del propio rol cuando es el de administrador, que no tiene asignación guardada.</param>
/// <param name="RoleName">Clave del rol predefinido o nombre del rol del tenant.</param>
internal sealed record RoleAssignment(Guid Id, Guid RoleId, string? TemplateKey, string RoleName, DataScopeRef? Scope);

/// <summary>Roles de cada usuario, con su alcance.</summary>
internal sealed class RoleAssignments(
    IRoleRepository roles,
    IUserRepository users,
    AccessDelegation delegation,
    IScopeResolver scopes,
    IIntegrationEventPublisher events,
    IEffectiveAccessCache cache,
    IUserAccessCache userCache,
    ISecurityLog securityLog,
    ITenantContext tenant)
{
    public async Task<Result<IReadOnlyList<RoleAssignment>>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (await users.FindAsync(userId, cancellationToken) is not { } user)
        {
            return Result.Failure<IReadOnlyList<RoleAssignment>>(UserErrors.NotFound);
        }

        var assignments = await roles.ListAssignmentsAsync(userId, cancellationToken);
        var names = await roles.GetNamesAsync([.. assignments.Select(a => a.RoleId).Distinct()], cancellationToken);
        var result = assignments
            .Select(a => new RoleAssignment(a.Id, a.RoleId, PredefinedRoles.FindKey(a.RoleId), names[a.RoleId], a.Scope))
            .ToList();
        if (user.IsAdministrator)
        {
            result.Insert(0, AdministratorAssignment);
        }

        return Result.Success<IReadOnlyList<RoleAssignment>>(result);
    }

    public async Task<Result<RoleAssignment>> AssignAsync(
        Guid userId, Guid roleId, DataScopeRef? scope, CancellationToken cancellationToken)
    {
        if (roleId == PredefinedRoles.AdministratorId)
        {
            if (scope is not null)
            {
                return Result.Failure<RoleAssignment>(RoleErrors.AdministratorScope);
            }

            var changed = await ChangeAdministratorAsync(userId, true, cancellationToken);
            return changed.IsSuccess ? Result.Success(AdministratorAssignment) : Result.Failure<RoleAssignment>(changed.Error);
        }

        if (await users.FindAsync(userId, cancellationToken) is not { } user)
        {
            return Result.Failure<RoleAssignment>(UserErrors.NotFound);
        }

        var templateKey = PredefinedRoles.FindKey(roleId);
        var role = templateKey is null ? await roles.FindAsync(roleId, cancellationToken) : null;
        if (templateKey is null && role is null)
        {
            return Result.Failure<RoleAssignment>(RoleErrors.NotFound);
        }

        if (scope is { } wanted && !await scopes.ExistsAsync(wanted, cancellationToken))
        {
            return Result.Failure<RoleAssignment>(RoleErrors.ScopeInvalid);
        }

        var own = await delegation.GetOwnAccessAsync(cancellationToken);
        if (!own.IsAdministrator && userId == delegation.User.Id)
        {
            return Result.Failure<RoleAssignment>(RoleErrors.OwnAccess);
        }

        var granted = new AssignedRole(
            roleId,
            templateKey,
            scope,
            [.. role?.Permissions.Select(p => p.PermissionCode) ?? []],
            role?.Limits.ToDictionary(l => l.LimitKey, l => l.Value) ?? []);
        if (!await delegation.CoversAsync(own, granted, cancellationToken))
        {
            return Result.Failure<RoleAssignment>(RoleErrors.ExceedsOwnAccess);
        }

        var assignment = UserRole.Assign(userId, roleId, scope);
        await roles.ExecuteInTransactionAsync(
            async ct =>
            {
                if (templateKey is not null)
                {
                    await roles.EnsurePredefinedAsync(roleId, ct);
                }

                roles.Add(assignment);
                events.Publish(new RolesChanged());
                await roles.SaveChangesAsync(ct);
                return true;
            },
            cancellationToken);
        await CompleteAsync(SecurityCodes.RoleAssigned, user, roleId, scope);
        return Result.Success(new RoleAssignment(assignment.Id, roleId, templateKey, templateKey ?? role!.Name, scope));
    }

    public async Task<Result> UnassignAsync(Guid userId, Guid assignmentId, CancellationToken cancellationToken)
    {
        if (assignmentId == PredefinedRoles.AdministratorId)
        {
            return await ChangeAdministratorAsync(userId, false, cancellationToken);
        }

        if (await users.FindAsync(userId, cancellationToken) is not { } user)
        {
            return Result.Failure(UserErrors.NotFound);
        }

        if ((await roles.ListAssignmentsAsync(userId, cancellationToken)).FirstOrDefault(a => a.Id == assignmentId) is not { } assignment)
        {
            return Result.Failure(RoleErrors.AssignmentNotFound);
        }

        if (userId == delegation.User.Id && !(await delegation.GetOwnAccessAsync(cancellationToken)).IsAdministrator)
        {
            return Result.Failure(RoleErrors.OwnAccess);
        }

        roles.Remove(assignment);
        events.Publish(new RolesChanged());
        await roles.SaveChangesAsync(cancellationToken);
        await CompleteAsync(SecurityCodes.RoleUnassigned, user, assignment.RoleId, assignment.Scope);
        return Result.Success();
    }

    private static RoleAssignment AdministratorAssignment { get; } =
        new(PredefinedRoles.AdministratorId, PredefinedRoles.AdministratorId, DefaultRoles.Administrator, DefaultRoles.Administrator, null);

    private async Task<Result> ChangeAdministratorAsync(Guid userId, bool administrator, CancellationToken cancellationToken)
    {
        if (!(await delegation.GetOwnAccessAsync(cancellationToken)).IsAdministrator)
        {
            return Result.Failure(RoleErrors.AdministratorRequired);
        }

        var changed = await users.ExecuteInTransactionAsync(
            async ct =>
            {
                // Igual que al bloquear: primero el bloqueo de filas y después la lectura.
                var administrators = await users.LockActiveAdministratorsAsync(ct);
                if (await users.FindAsync(userId, ct) is not { } user)
                {
                    return Result.Failure<AppUser>(UserErrors.NotFound);
                }

                if (user.IsAdministrator == administrator)
                {
                    return Result.Failure<AppUser>(administrator ? RoleErrors.AlreadyAssigned : RoleErrors.AssignmentNotFound);
                }

                if (!administrator && administrators.Count == 1 && administrators[0] == userId)
                {
                    return Result.Failure<AppUser>(UserErrors.LastAdministrator);
                }

                user.SetAdministrator(administrator);
                events.Publish(new RolesChanged());
                await users.SaveChangesAsync(ct);
                return Result.Success(user);
            },
            cancellationToken);
        if (changed.IsFailure)
        {
            return Result.Failure(changed.Error);
        }

        await CompleteAsync(
            administrator ? SecurityCodes.RoleAssigned : SecurityCodes.RoleUnassigned, changed.Value, PredefinedRoles.AdministratorId, null);
        return Result.Success();
    }

    private async Task CompleteAsync(string code, AppUser user, Guid roleId, DataScopeRef? scope)
    {
        if (user.KeycloakSubject is { } subject)
        {
            userCache.Invalidate(subject);
        }

        await cache.TryInvalidateAsync(tenant.TenantId!.Value);
        await securityLog.WriteAsync(
            new SecurityEvent(
                code,
                SecurityOutcome.Succeeded,
                delegation.User.Subject,
                new Dictionary<string, string?>
                {
                    ["targetUserId"] = user.Id.ToString(),
                    ["roleId"] = roleId.ToString(),
                    ["scopeKind"] = scope?.Kind.ToString(),
                    ["scopeId"] = scope?.Id.ToString(),
                }));
    }
}
