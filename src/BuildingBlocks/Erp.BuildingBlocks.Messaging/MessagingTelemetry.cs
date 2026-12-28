using System.Diagnostics.Metrics;
using Dapper;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;
using Wolverine;

namespace Erp.BuildingBlocks.Messaging;

/// <summary>Tenant y correlación en los logs del handler mientras se ejecuta.</summary>
public sealed class MessageLogScope(IDisposable? scope)
{
    public void End() => scope?.Dispose();
}

/// <summary>
/// Middleware de Wolverine de todos los mensajes: mide cuánto esperó cada uno y pone el tenant y la correlación en los logs del handler. Es
/// síncrono a propósito: un alcance de logs abierto en un método asíncrono se pierde al volver a quien lo llamó.
/// </summary>
public static class MessageTelemetryMiddleware
{
    public const string QueueTimeMetric = "erp.messaging.queue.time";

    private static readonly Histogram<double> QueueTime = ErpTelemetry.Meter.CreateHistogram(
        QueueTimeMetric,
        "s",
        "Desde que se publicó un mensaje hasta que lo tomó un worker.",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 120, 300, 900, 3600] });

    public static MessageLogScope Before(Envelope envelope, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(loggers);
        // Un reintento o un mensaje programado esperan a propósito.
        if (envelope.Attempts <= 1 && envelope.ScheduledTime is null && envelope.SentAt != default)
        {
            QueueTime.Record(
                Math.Max(0, (DateTimeOffset.UtcNow - envelope.SentAt).TotalSeconds),
                new KeyValuePair<string, object?>("message_type", envelope.MessageType));
        }

        return new MessageLogScope(loggers.CreateLogger(typeof(MessageTelemetryMiddleware)).BeginScope(new Dictionary<string, object?>
        {
            [ErpTelemetry.TenantId] = envelope.TenantId, [ErpTelemetry.CorrelationId] = envelope.CorrelationId,
        }));
    }

    public static void Finally(MessageLogScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        scope.End();
    }
}

/// <summary>
/// Mensajes que esperan: en RabbitMQ (por consumir y con error) y en el outbox de cada base (confirmados con su cambio de negocio y aún sin
/// enviar). Un outbox que no baja significa que RabbitMQ no los recibe.
/// </summary>
internal sealed class QueueDepthProbe(IConfiguration configuration, ITenantDatabaseDirectory shards) : IMetricsProbe
{
    public const string MetricName = "erp.queue.depth";

    private const string OutboxSql = $"SELECT count(*) FROM {ErpMessagingExtensions.StorageSchema}.wolverine_outgoing_envelopes";

    private static readonly Gauge<long> Depth = ErpTelemetry.Meter.CreateGauge<long>(
        MetricName, "{message}", "Mensajes que esperan en cada cola.");

    public async Task CollectAsync(CancellationToken cancellationToken)
    {
        await RecordOutboxAsync(
            "platform", configuration.GetConnectionString(PersistenceServiceCollectionExtensions.PlatformConnectionStringName)!, cancellationToken);
        foreach (var shard in await shards.ListAsync(cancellationToken))
        {
            await RecordOutboxAsync(shard.ShardKey, shard.ConnectionString, cancellationToken);
        }

        await RecordBrokerAsync(cancellationToken);
    }

    private static async Task RecordOutboxAsync(string database, string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        Record("outbox", await connection.ExecuteScalarAsync<long>(new CommandDefinition(OutboxSql, cancellationToken: cancellationToken)), database);
    }

    private async Task RecordBrokerAsync(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(configuration.GetConnectionString(ErpMessagingExtensions.RabbitMqConnectionStringName)!),
            ClientProvidedName = "erp-metrics",
            AutomaticRecoveryEnabled = false,
        };
        await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        foreach (var queue in new[] { ErpMessagingExtensions.IntegrationEventsQueue, ErpMessagingExtensions.ErrorQueue })
        {
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
            var declared = await channel.QueueDeclarePassiveAsync(queue, cancellationToken);
            Record(queue, declared.MessageCount, "rabbitmq");
        }
    }

    private static void Record(string queue, long count, string source) => Depth.Record(count, new("queue", queue), new("source", source));
}

public static class MessagingTelemetryExtensions
{
    /// <summary>Mide las colas. Solo en Erp.Worker, junto con <see cref="MetricsProbeExtensions.AddErpMetricsProbes"/>.</summary>
    public static IServiceCollection AddErpQueueMetrics(this IServiceCollection services) =>
        services.AddScoped<IMetricsProbe, QueueDepthProbe>();
}
