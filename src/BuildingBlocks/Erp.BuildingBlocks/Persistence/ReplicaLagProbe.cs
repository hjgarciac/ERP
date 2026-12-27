using System.Diagnostics.Metrics;
using Dapper;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Tenancy;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// Retraso de la réplica de lectura de cada shard que tenga una (ADR-0032). Compara posiciones del registro de cambios, no solo horas: con la
/// principal sin actividad, la hora de la última transacción aplicada envejece aunque la réplica esté al día.
/// </summary>
internal sealed class ReplicaLagProbe(ITenantDatabaseDirectory shards, ShardConnectionValidator connections) : IMetricsProbe
{
    public const string MetricName = "erp.replica.lag";

    private static readonly Gauge<double> Lag = ErpTelemetry.Meter.CreateGauge<double>(
        MetricName, "s", "Segundos que la réplica de lectura va por detrás de la principal.");

    public async Task CollectAsync(CancellationToken cancellationToken)
    {
        foreach (var shard in await shards.ListAsync(cancellationToken))
        {
            if (shard.ReadConnectionString is { } replica)
            {
                Lag.Record(
                    await MeasureAsync(shard.ConnectionString, replica, cancellationToken),
                    new KeyValuePair<string, object?>("shard", shard.ShardKey));
            }
        }
    }

    /// <returns>Cero si la réplica ya aplicó todo lo que la principal tenía escrito al empezar a medir, o si no es una réplica.</returns>
    internal async Task<double> MeasureAsync(string primary, string replica, CancellationToken cancellationToken)
    {
        string position;
        await using (var connection = await connections.OpenAsync(primary, cancellationToken))
        {
            position = (await connection.ExecuteScalarAsync<string>(new CommandDefinition(
                "SELECT pg_current_wal_lsn()::text", cancellationToken: cancellationToken)))!;
        }

        await using var reader = await connections.OpenAsync(replica, cancellationToken);
        return await reader.ExecuteScalarAsync<double>(new CommandDefinition(
            """
            SELECT CASE WHEN NOT pg_is_in_recovery() OR pg_last_wal_replay_lsn() >= @position::pg_lsn THEN 0
                        ELSE coalesce(extract(epoch FROM clock_timestamp() - pg_last_xact_replay_timestamp()), 0) END::float8
            """,
            new { position }, cancellationToken: cancellationToken));
    }
}
