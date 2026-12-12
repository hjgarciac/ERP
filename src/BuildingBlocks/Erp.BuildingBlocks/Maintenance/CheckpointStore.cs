using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;

namespace Erp.BuildingBlocks.Maintenance;

/// <summary>
/// Hasta dónde leyó un proceso que consume una fuente externa por fecha (<c>infra.process_checkpoint</c>). Sobrevive a
/// reinicios y <see cref="AdvanceAsync"/> solo avanza, aunque haya varios workers. Sin tenant en el alcance se guarda en la base de plataforma.
/// </summary>
public interface ICheckpointStore
{
    Task<DateTimeOffset?> GetAsync(string name, CancellationToken cancellationToken);

    Task AdvanceAsync(string name, DateTimeOffset position, CancellationToken cancellationToken);

    /// <summary>
    /// Anota desde dónde falta procesar algo. Al revés que <see cref="AdvanceAsync"/>, si ya existe conserva la posición
    /// más antigua.
    /// </summary>
    Task HoldAsync(string name, DateTimeOffset position, CancellationToken cancellationToken);

    /// <summary>Puntos cuyo nombre empieza por <paramref name="prefix"/>.</summary>
    Task<IReadOnlyList<Checkpoint>> ListAsync(string prefix, CancellationToken cancellationToken);

    /// <summary>Borra el punto solo si nadie lo ha anotado de nuevo desde que se leyó.</summary>
    Task ReleaseAsync(Checkpoint checkpoint, CancellationToken cancellationToken);
}

/// <param name="Version">Cambia cada vez que se anota.</param>
public sealed record Checkpoint(string Name, DateTimeOffset Position, long Version);

internal sealed class CheckpointStore(ScopeConnectionFactory connections, TimeProvider clock) : ICheckpointStore
{
    public async Task<DateTimeOffset?> GetAsync(string name, CancellationToken cancellationToken)
    {
        await using var scope = await connections.BeginAsync(cancellationToken);
        var position = await scope.Connection.QuerySingleOrDefaultAsync<DateTime?>(new CommandDefinition(
            "SELECT position FROM infra.process_checkpoint WHERE tenant_id = @TenantId AND name = @name",
            new { TenantId = connections.ScopeTenantId, name },
            scope.Transaction,
            cancellationToken: cancellationToken));
        await scope.CommitAsync(cancellationToken);
        return position is { } value ? AsUtc(value) : null;
    }

    public Task AdvanceAsync(string name, DateTimeOffset position, CancellationToken cancellationToken) =>
        SaveAsync(
            """
            INSERT INTO infra.process_checkpoint (tenant_id, name, position, created_at, created_by, updated_at)
            VALUES (@TenantId, @name, @position, @now, @user, @now)
            ON CONFLICT (tenant_id, name) DO UPDATE
                SET position = greatest(process_checkpoint.position, excluded.position), updated_at = excluded.updated_at, updated_by = @user
            """,
            name,
            position,
            cancellationToken);

    public Task HoldAsync(string name, DateTimeOffset position, CancellationToken cancellationToken) =>
        SaveAsync(
            """
            INSERT INTO infra.process_checkpoint (tenant_id, name, position, created_at, created_by, updated_at)
            VALUES (@TenantId, @name, @position, @now, @user, @now)
            ON CONFLICT (tenant_id, name) DO UPDATE
                SET position = least(process_checkpoint.position, excluded.position), updated_at = excluded.updated_at, updated_by = @user
            """,
            name,
            position,
            cancellationToken);

    public async Task<IReadOnlyList<Checkpoint>> ListAsync(string prefix, CancellationToken cancellationToken)
    {
        await using var scope = await connections.BeginAsync(cancellationToken);
        // xmin cambia con cada escritura de la fila.
        var rows = await scope.Connection.QueryAsync<(string Name, DateTime Position, long Version)>(new CommandDefinition(
            """
            SELECT name, position, xmin::text::bigint FROM infra.process_checkpoint
            WHERE tenant_id = @TenantId AND starts_with(name, @prefix) ORDER BY position, name
            """,
            new { TenantId = connections.ScopeTenantId, prefix },
            scope.Transaction,
            cancellationToken: cancellationToken));
        await scope.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new Checkpoint(r.Name, AsUtc(r.Position), r.Version))];
    }

    public async Task ReleaseAsync(Checkpoint checkpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        await using var scope = await connections.BeginAsync(cancellationToken);
        await scope.Connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM infra.process_checkpoint WHERE tenant_id = @TenantId AND name = @Name AND xmin::text::bigint = @Version",
            new { TenantId = connections.ScopeTenantId, checkpoint.Name, checkpoint.Version },
            scope.Transaction,
            cancellationToken: cancellationToken));
        await scope.CommitAsync(cancellationToken);
    }

    private static DateTimeOffset AsUtc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private async Task SaveAsync(string sql, string name, DateTimeOffset position, CancellationToken cancellationToken)
    {
        await using var scope = await connections.BeginAsync(cancellationToken);
        await scope.Connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { TenantId = connections.ScopeTenantId, name, position = position.UtcDateTime, now = clock.GetUtcNow().UtcDateTime, user = SystemUser.Id },
            scope.Transaction,
            cancellationToken: cancellationToken));
        await scope.CommitAsync(cancellationToken);
    }
}
