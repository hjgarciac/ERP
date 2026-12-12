using Dapper;
using Erp.BuildingBlocks.Persistence;

namespace Erp.BuildingBlocks.Maintenance;

/// <summary>
/// Hasta dónde leyó un proceso que consume una fuente externa por fecha (<c>infra.process_checkpoint</c>). Sobrevive a
/// reinicios y solo avanza, aunque haya varios workers. Sin tenant en el alcance se guarda en la base de plataforma.
/// </summary>
public interface ICheckpointStore
{
    Task<DateTimeOffset?> GetAsync(string name, CancellationToken cancellationToken);

    Task AdvanceAsync(string name, DateTimeOffset position, CancellationToken cancellationToken);
}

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
        return position is { } value ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null;
    }

    public async Task AdvanceAsync(string name, DateTimeOffset position, CancellationToken cancellationToken)
    {
        await using var scope = await connections.BeginAsync(cancellationToken);
        await scope.Connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO infra.process_checkpoint (tenant_id, name, position, updated_at)
            VALUES (@TenantId, @name, @position, @now)
            ON CONFLICT (tenant_id, name) DO UPDATE
                SET position = greatest(process_checkpoint.position, excluded.position), updated_at = excluded.updated_at
            """,
            new { TenantId = connections.ScopeTenantId, name, position = position.UtcDateTime, now = clock.GetUtcNow().UtcDateTime },
            scope.Transaction,
            cancellationToken: cancellationToken));
        await scope.CommitAsync(cancellationToken);
    }
}
