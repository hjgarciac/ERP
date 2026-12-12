using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Erp.BuildingBlocks.Hosting.Health;

/// <summary>Registra en el log cada cambio de estado de un check (los logs van a OTLP con el resto).</summary>
internal sealed partial class LoggingHealthCheckPublisher(ILogger<LoggingHealthCheckPublisher> logger) : IHealthCheckPublisher
{
    private readonly Dictionary<string, HealthStatus> _lastStatus = new(StringComparer.Ordinal);

    public Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_lastStatus)
        {
            foreach (var (name, entry) in report.Entries)
            {
                if (_lastStatus.TryGetValue(name, out var previous) && previous == entry.Status)
                {
                    continue;
                }

                _lastStatus[name] = entry.Status;
                if (entry.Status == HealthStatus.Healthy)
                {
                    LogHealthy(logger, name, entry.Description);
                }
                else
                {
                    LogUnhealthy(logger, entry.Exception, name, entry.Status, entry.Description);
                }
            }
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "Health check {Check}: Healthy. {Description}")]
    private static partial void LogHealthy(ILogger logger, string check, string? description);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Warning, Message = "Health check {Check}: {Status}. {Description}")]
    private static partial void LogUnhealthy(ILogger logger, Exception? exception, string check, HealthStatus status, string? description);
}
