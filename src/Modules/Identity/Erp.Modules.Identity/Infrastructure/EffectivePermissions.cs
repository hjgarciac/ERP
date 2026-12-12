using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Application.Access;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Domain.Roles;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Identity.Infrastructure;

/// <summary>Permisos efectivos del tenant actual: caché compartida y, si falta, la base. Recuerda lo leído en el alcance.</summary>
internal sealed class EffectivePermissions(
    IdentityDbContext db, IEffectiveAccessCache cache, PermissionCatalog catalog, ITenantContext tenant)
    : IPermissionResolver, IEffectiveAccessReader, IUserRoleReader
{
    private readonly Dictionary<Guid, EffectiveAccess> _read = [];

    public async Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
        tenantId == tenant.TenantId
            ? (await GetAsync(userId, cancellationToken)).Expand(catalog)
            : throw new InvalidOperationException("Solo se pueden leer los permisos del tenant del alcance.");

    public async Task<EffectiveAccess> GetAsync(Guid subject, CancellationToken cancellationToken)
    {
        if (_read.TryGetValue(subject, out var known))
        {
            return known;
        }

        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");
        var cached = await cache.ReadAsync(tenantId, subject);
        if (cached.Access is not { } access)
        {
            access = await LoadAsync(subject, cancellationToken);
            if (cached.Generation is { } generation)
            {
                await cache.WriteAsync(tenantId, subject, generation, access);
            }
        }

        _read[subject] = access;
        return access;
    }

    public Task<IReadOnlyCollection<Guid>> GetRoleIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyCollection<Guid>>(
            async ct =>
            {
                var ids = await db.UserRoles.Where(r => r.UserId == userId).Select(r => r.RoleId).Distinct().ToListAsync(ct);
                if (await db.Users.AnyAsync(u => u.Id == userId && u.IsAdministrator, ct))
                {
                    ids.Add(PredefinedRoles.AdministratorId);
                }

                return ids;
            },
            cancellationToken);

    private Task<EffectiveAccess> LoadAsync(Guid subject, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var user = await db.Users.Where(u => u.KeycloakSubject == subject)
                    .Select(u => new { u.Id, u.IsAdministrator })
                    .FirstOrDefaultAsync(ct);
                if (user is null)
                {
                    return EffectiveAccess.None;
                }

                var assignments = await db.UserRoles.AsNoTracking().Where(r => r.UserId == user.Id).ToListAsync(ct);
                var roleIds = assignments.Select(a => a.RoleId).Distinct().ToList();
                var roles = await db.Roles.AsNoTracking().AsSplitQuery()
                    .Include(r => r.Permissions)
                    .Include(r => r.Limits)
                    .Where(r => roleIds.Contains(r.Id))
                    .ToDictionaryAsync(r => r.Id, ct);

                // Sin el rol, alguien lo eliminó entre las dos lecturas (junto con la asignación).
                return new EffectiveAccess(
                    user.IsAdministrator,
                    [.. assignments.Where(a => roles.ContainsKey(a.RoleId)).Select(a => Describe(a, roles[a.RoleId]))]);
            },
            cancellationToken);

    private static AssignedRole Describe(UserRole assignment, Role role) => new(
        role.Id,
        role.TemplateKey,
        assignment.Scope,
        [.. role.Permissions.Select(p => p.PermissionCode)],
        role.Limits.ToDictionary(l => l.LimitKey, l => l.Value));
}
