using System.Diagnostics.Metrics;
using System.Reflection;
using Erp.BuildingBlocks.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Erp.BuildingBlocks.Hosting.Observability;

public static class ObservabilityExtensions
{
    /// <summary>
    /// Endpoint OTLP (p. ej. <c>http://localhost:4317</c>). Se lee de la configuración (appsettings o variable
    /// de entorno); si falta, la telemetría se recolecta pero no se exporta.
    /// </summary>
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>Sobrescribe el nombre de servicio por defecto del host.</summary>
    public const string ServiceNameKey = "OTEL_SERVICE_NAME";

    /// <summary>Fuente de trazas y medidor que publica Npgsql (sin paquete adicional).</summary>
    private const string NpgsqlInstrumentationName = "Npgsql";

    /// <summary>Fuente de trazas y medidor de Wolverine (envío, recepción y ejecución de mensajes).</summary>
    private const string WolverineInstrumentationName = "Wolverine";

    /// <summary>
    /// Combinaciones de atributos que guarda cada métrica. El límite de OpenTelemetry (2.000) no alcanza para las que llevan el tenant: pasado
    /// ese número junta el resto en una sola serie y se pierde de quién es.
    /// </summary>
    private const int SeriesPerMetric = 50_000;

    /// <summary>Trazas, métricas y logs con OpenTelemetry, exportados por OTLP cuando hay endpoint configurado.</summary>
    public static TBuilder AddErpObservability<TBuilder>(this TBuilder builder, string defaultServiceName)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultServiceName);

        var serviceName = builder.Configuration[ServiceNameKey] is { Length: > 0 } configured ? configured : defaultServiceName;
        var serviceVersion = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
            logging.AddProcessor(new LogContextProcessor());
        });

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName, serviceVersion: serviceVersion, serviceInstanceId: Environment.MachineName)
                .AddAttributes([new("deployment.environment.name", builder.Environment.EnvironmentName)]))
            .WithTracing(tracing => tracing
                .AddProcessor(new ActivityContextProcessor())
                .AddAspNetCoreInstrumentation(options => options.Filter = IsNotHealthProbe)
                .AddHttpClientInstrumentation()
                .AddSource(ErpTelemetry.Name)
                .AddSource(NpgsqlInstrumentationName)
                .AddSource(WolverineInstrumentationName))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter(ErpTelemetry.Name)
                .AddMeter(NpgsqlInstrumentationName)
                .AddView(instrument => instrument.Meter.Name == ErpTelemetry.Name && instrument is (Counter<long> or Gauge<long>)
                    ? new MetricStreamConfiguration { CardinalityLimit = SeriesPerMetric }
                    : null));

        if (!string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpointKey]))
        {
            telemetry.UseOtlpExporter();
        }

        return builder;
    }

    /// <summary>Las sondas de salud son muy frecuentes y no aportan a las trazas.</summary>
    private static bool IsNotHealthProbe(HttpContext context) =>
        !context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
}
