using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace Erp.BuildingBlocks.Hosting.Health;

/// <summary>PING a Redis por la conexión compartida del proceso.</summary>
internal sealed class RedisHealthCheck(IConnectionMultiplexer redis) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var latency = await redis.GetDatabase().PingAsync();
            return HealthCheckResult.Healthy(
                "PING respondido.",
                new Dictionary<string, object> { ["latency_ms"] = Math.Round(latency.TotalMilliseconds, 2) });
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or ObjectDisposedException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Redis no disponible.", ex);
        }
    }
}
