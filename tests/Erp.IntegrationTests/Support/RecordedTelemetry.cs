using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Globalization;
using Erp.BuildingBlocks.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Erp.IntegrationTests.Support;

public sealed record RecordedMetric(string Name, double Value, IReadOnlyDictionary<string, object?> Tags)
{
    public string? Tag(string key) => Tags.GetValueOrDefault(key)?.ToString();
}

/// <summary>Lo que publica el medidor del ERP mientras vive. Otras pruebas corren a la vez: filtre por tenant o por fuente.</summary>
public sealed class RecordedMetrics : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentQueue<RecordedMetric> _recorded = new();

    public RecordedMetrics()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == ErpTelemetry.Name)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<int>(Record);
        _listener.SetMeasurementEventCallback<long>(Record);
        _listener.SetMeasurementEventCallback<double>(Record);
        _listener.Start();
    }

    public IReadOnlyList<RecordedMetric> Of(string name) => [.. _recorded.Where(m => m.Name == name)];

    public IReadOnlyList<RecordedMetric> Of(string name, Guid tenantId) =>
        [.. Of(name).Where(m => m.Tag(ErpTelemetry.TenantId) == tenantId.ToString())];

    /// <summary>Lee ahora las que se calculan al exportarlas.</summary>
    public IReadOnlyList<RecordedMetric> Observe(string name, Guid tenantId)
    {
        var before = Of(name, tenantId).Count;
        _listener.RecordObservableInstruments();
        return [.. Of(name, tenantId).Skip(before)];
    }

    public void Dispose() => _listener.Dispose();

    private void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
        where T : struct, IConvertible =>
        _recorded.Enqueue(new RecordedMetric(instrument.Name, value.ToDouble(CultureInfo.InvariantCulture), tags.ToArray().ToDictionary(t => t.Key, t => t.Value)));
}

public sealed record RecordedLog(int EventId, string Message, IReadOnlyDictionary<string, object?> Scope);

/// <summary>Los logs con los alcances que tenían abiertos al escribirse.</summary>
public sealed class RecordingLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public ConcurrentQueue<RecordedLog> Logs { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Recorder(this);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
    }

    private sealed class Recorder(RecordingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull =>
            owner._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            var scope = new Dictionary<string, object?>();
            owner._scopes.ForEachScope(
                static (item, into) =>
                {
                    if (item is IEnumerable<KeyValuePair<string, object>> values)
                    {
                        foreach (var (key, value) in values)
                        {
                            into[key] = value;
                        }
                    }
                },
                scope);
            owner.Logs.Enqueue(new RecordedLog(eventId.Id, formatter(state, exception), scope));
        }
    }
}
