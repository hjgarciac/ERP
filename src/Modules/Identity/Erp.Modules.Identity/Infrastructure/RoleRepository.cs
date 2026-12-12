using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Application.Access;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Domain.Security;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Identity.Infrastructure;

internal sealed class RoleRepository(IdentityDbContext db, ITenantContext tenant, ICurrentUser user) : IRoleRepository
{
    public Task<Role?> FindAsync(Guid roleId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Roles.AsSplitQuery().Include(r => r.Permissions).Include(r => r.Limits)
                .FirstOrDefaultAsync(r => r.Id == roleId && r.TemplateKey == null, ct),
            cancellationToken);

    public Task<bool> NameExistsAsync(string name, Guid? exceptRoleId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.Roles.AnyAsync(
                r => r.TemplateKey == null && r.Id != exceptRoleId &&
                    EF.Functions.ILike(r.Name, UserQueries.EscapeLike(name), "\\"),
                ct),
            cancellationToken);

    public void Add(Role role) => db.Roles.Add(role);

    public void Remove(Role role) => db.Roles.Remove(role);

    public uint GetVersion(Role role) => db.GetVersion(role);

    public void ExpectVersion(Role role, uint version)
    {
        db.ExpectVersion(role, version);
        // xmin solo cambia y se comprueba si se actualiza la fila del rol: se fuerza aunque solo cambien sus permisos.
        db.Entry(role).Property(r => r.Name).IsModified = true;
    }

    public async Task EnsurePredefinedAsync(Guid roleId, CancellationToken cancellationToken)
    {
        var key = PredefinedRoles.FindKey(roleId) ?? throw new ArgumentException("No es un rol predefinido.", nameof(roleId));
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO identity.role (tenant_id, id, name, template_key, created_at, created_by)
            VALUES ({tenant.TenantId}, {roleId}, {key}, {key}, now(), {user.UserId})
            ON CONFLICT (tenant_id, id) DO NOTHING
            """,
            cancellationToken);
    }

    public Task<IReadOnlyList<UserRole>> ListAssignmentsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<UserRole>>(
            async ct => await db.UserRoles.Where(r => r.UserId == userId).OrderBy(r => r.Id).ToListAsync(ct), cancellationToken);

    public Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(
        IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async ct => await db.Roles.Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct), cancellationToken);

    public void Add(UserRole assignment) => db.UserRoles.Add(assignment);

    public void Remove(UserRole assignment) => db.UserRoles.Remove(assignment);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (Translate(ex.InnerException as PostgresException) is { } error)
        {
            throw new DomainException(error);
        }
    }

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(work, cancellationToken);

    private SharedKernel.Results.Error? Translate(PostgresException? exception) => exception switch
    {
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: RoleConfiguration.NameIndex } => RoleErrors.NameTaken,
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: UserRoleConfiguration.AssignmentIndex } => RoleErrors.AlreadyAssigned,
        // Al eliminar un rol asignado, o al asignar uno que otra petición acaba de eliminar.
        { SqlState: PostgresErrorCodes.ForeignKeyViolation, TableName: "user_role" } =>
            db.ChangeTracker.Entries<Role>().Any(e => e.State == EntityState.Deleted) ? RoleErrors.InUse : RoleErrors.NotFound,
        _ => null,
    };
}

/// <summary>Lista de los roles definidos por el tenant.</summary>
internal sealed class RoleQueries(IdentityDbContext db)
{
    private static readonly Keyset<Role> ByName = Keyset.For<Role>().Ascending(r => r.Name).Unique(r => r.Id);

    public Task<CursorPage<Role>> ListAsync(string? search, PageRequest page, CancellationToken cancellationToken)
    {
        IQueryable<Role> query = db.Roles.AsNoTracking().Include(r => r.Permissions).Where(r => r.TemplateKey == null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{UserQueries.EscapeLike(search.Trim())}%";
            query = query.Where(r => EF.Functions.ILike(r.Name, pattern, "\\"));
        }

        return db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(ByName, page, ct), cancellationToken);
    }
}

internal sealed class SegregationRuleRepository(IdentityDbContext db) : ISegregationRuleRepository
{
    public Task<IReadOnlyList<SegregationRule>> ListAsync(CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<SegregationRule>>(
            async ct => await db.SegregationRules.AsNoTracking().ToListAsync(ct), cancellationToken);

    public Task<SegregationRule?> FindAsync(string resourceType, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.SegregationRules.FirstOrDefaultAsync(r => r.ResourceType == resourceType, ct), cancellationToken);

    public void Add(SegregationRule rule) => db.SegregationRules.Add(rule);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Dos personas configuraron la misma regla por primera vez a la vez.
            throw new DomainException(CommonErrors.ConcurrencyConflict);
        }
    }
}
