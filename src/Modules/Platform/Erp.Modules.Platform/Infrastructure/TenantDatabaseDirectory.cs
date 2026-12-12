using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class TenantDatabaseDirectory(
    PlatformDbContext db,
    ConnectionStringProtector protector,
    ICurrentUser currentUser,
    TimeProvider clock)
    : ITenantDatabaseDirectory
{
    public async Task<IReadOnlyList<TenantShard>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await db.TenantDatabases.AsNoTracking().OrderBy(d => d.ShardKey).ToListAsync(cancellationToken);
        return [.. rows.Select(d => new TenantShard(d.ShardKey, protector.Unprotect(d.ProtectedConnectionString), ToKind(d.Kind)))];
    }

    public async Task RegisterAsync(TenantShard shard, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shard);
        var kind = shard.Kind == TenantDatabaseKind.Dedicated ? ShardKind.Dedicated : ShardKind.Shared;
        var existing = await db.TenantDatabases.FirstOrDefaultAsync(d => d.ShardKey == shard.ShardKey, cancellationToken);
        if (existing is null)
        {
            db.TenantDatabases.Add(new TenantDatabase(shard.ShardKey, protector.Protect(shard.ConnectionString), kind));
        }
        else if (existing.Kind != kind || protector.Unprotect(existing.ProtectedConnectionString) != shard.ConnectionString)
        {
            existing.Update(protector.Protect(shard.ConnectionString), kind);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Un solo UPDATE por shard (puede tener miles de tenants), con columnas de auditoría.</summary>
    public async Task RecordSchemaVersionAsync(string shardKey, string schemaVersion, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaVersion);
        var now = clock.GetUtcNow();
        var userId = currentUser.UserId;
        await db.Tenants
            .Where(t => t.ShardKey == shardKey && (t.SchemaVersion == null || t.SchemaVersion != schemaVersion))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.SchemaVersion, schemaVersion)
                    .SetProperty(t => EF.Property<DateTimeOffset?>(t, AuditColumns.UpdatedAt), now)
                    .SetProperty(t => EF.Property<Guid?>(t, AuditColumns.UpdatedBy), userId),
                cancellationToken);
    }

    private static TenantDatabaseKind ToKind(ShardKind kind) =>
        kind == ShardKind.Dedicated ? TenantDatabaseKind.Dedicated : TenantDatabaseKind.Shared;
}
