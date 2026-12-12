using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Domain.Security;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Identity.Infrastructure;

internal sealed class UserRepository(IdentityDbContext db, ITenantContext tenant) : IUserRepository
{
    public Task<AppUser?> FindAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct), cancellationToken);

    public Task<AppUser?> FindBySubjectAsync(Guid subject, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Users.FirstOrDefaultAsync(u => u.KeycloakSubject == subject, ct), cancellationToken);

    public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Users.AnyAsync(u => u.Email == email, ct), cancellationToken);

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> subjects, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async ct => await db.Users.Where(u => u.KeycloakSubject != null && subjects.Contains(u.KeycloakSubject.Value))
                .ToDictionaryAsync(u => u.KeycloakSubject!.Value, u => u.DisplayName, ct),
            cancellationToken);

    public Task<IReadOnlyList<Guid>> ListIdsAsync(Guid after, int limit, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<Guid>>(
            async ct => await db.Users.Where(u => u.Id > after).OrderBy(u => u.Id).Select(u => u.Id).Take(limit).ToListAsync(ct),
            cancellationToken);

    public async Task<IReadOnlyList<Guid>> LockActiveAdministratorsAsync(CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("El bloqueo de filas solo dura lo que la transacción: ábrala antes.");
        }

        // Siempre en el mismo orden: dos peticiones simultáneas esperan una a la otra en vez de trabarse.
        return await db.Database.SqlQuery<Guid>(
            $"""
            SELECT id FROM identity.app_user
            WHERE tenant_id = {tenant.TenantId} AND is_administrator AND status = {UserStatusNames.Active}
            ORDER BY id
            FOR UPDATE
            """).ToListAsync(cancellationToken);
    }

    public void Add(AppUser user) => db.Users.Add(user);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_app_user_tenant_id_email" })
        {
            throw new DomainException(UserErrors.EmailTaken);
        }
    }

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(work, cancellationToken);
}

internal sealed class SecurityPolicyRepository(IdentityDbContext db) : ISecurityPolicyRepository
{
    public Task<SecurityPolicy?> FindAsync(CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.SecurityPolicies.FirstOrDefaultAsync(ct), cancellationToken);

    public void Add(SecurityPolicy policy) => db.SecurityPolicies.Add(policy);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Dos administradores guardaron la primera política a la vez.
            throw new DomainException(CommonErrors.ConcurrencyConflict);
        }
    }
}

/// <summary>Lista de usuarios del tenant.</summary>
internal sealed class UserQueries(IdentityDbContext db)
{
    private static readonly Dictionary<string, Keyset<AppUser>> Sorts = new(StringComparer.Ordinal)
    {
        ["displayName"] = Keyset.For<AppUser>().Ascending(u => u.DisplayName).Unique(u => u.Id),
        ["-displayName"] = Keyset.For<AppUser>().Descending(u => u.DisplayName).Unique(u => u.Id, descending: true),
        ["email"] = Keyset.For<AppUser>().Ascending(u => u.Email).Unique(u => u.Id),
        ["-email"] = Keyset.For<AppUser>().Descending(u => u.Email).Unique(u => u.Id, descending: true),
    };

    public static bool IsValidSort(string sort) => Sorts.ContainsKey(sort);

    public Task<CursorPage<AppUser>> ListAsync(
        string? search, UserStatus? status, string? sort, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.Users.AsNoTracking();
        if (status is { } wanted)
        {
            query = query.Where(u => u.Status == wanted);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{EscapeLike(search.Trim())}%";
            query = query.Where(u => EF.Functions.ILike(u.DisplayName, pattern, "\\") || EF.Functions.ILike(u.Email, pattern, "\\"));
        }

        return db.ExecuteInTenantTransactionAsync(
            ct => query.ToCursorPageAsync(Sorts[sort ?? "displayName"], page, ct), cancellationToken);
    }

    internal static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
