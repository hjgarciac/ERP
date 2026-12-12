using Erp.BuildingBlocks.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using StackExchange.Redis;

namespace Erp.BuildingBlocks.Hosting.Health;

public static class HealthCheckExtensions
{
    /// <summary>Etiqueta de los checks que deciden si el proceso puede recibir tráfico (<c>/health/ready</c>).</summary>
    public const string ReadyTag = "ready";

    /// <summary>Base de plataforma (catálogo de tenants). La de negocio es <see cref="PersistenceServiceCollectionExtensions.ConnectionStringName"/>.</summary>
    public const string PlatformConnectionStringName = PersistenceServiceCollectionExtensions.PlatformConnectionStringName;

    public const string RedisConnectionStringName = "Redis";

    /// <summary>URI AMQP, p. ej. <c>amqp://usuario:clave@localhost:5672/erp</c>.</summary>
    public const string RabbitMqConnectionStringName = "RabbitMq";

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Checks de PostgreSQL (plataforma y negocio), Redis y RabbitMQ con la etiqueta <see cref="ReadyTag"/>.
    /// Falla al arrancar si falta alguna cadena de conexión, para no descubrirlo en la primera petición.
    /// </summary>
    public static IHealthChecksBuilder AddErpInfrastructureChecks(this IHealthChecksBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        var platform = RequiredConnectionString(configuration, PlatformConnectionStringName);
        var business = RequiredConnectionString(configuration, PersistenceServiceCollectionExtensions.ConnectionStringName);
        var redis = RequiredConnectionString(configuration, RedisConnectionStringName);
        var rabbitMq = RequiredConnectionString(configuration, RabbitMqConnectionStringName);

        // Conexión de Redis compartida por el proceso; la caché la reutilizará. No falla si Redis aún no está arriba.
        builder.Services.TryAddSingleton<IConnectionMultiplexer>(_ =>
        {
            var options = ConfigurationOptions.Parse(redis);
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });
        builder.Services.TryAddSingleton(serviceProvider => new RabbitMqHealthCheck(
            rabbitMq, serviceProvider.GetRequiredService<IHostEnvironment>().ApplicationName));

        return builder
            .AddCheck("postgres-platform", new PostgresHealthCheck(platform), HealthStatus.Unhealthy, [ReadyTag], CheckTimeout)
            .AddCheck("postgres-business", new PostgresHealthCheck(business), HealthStatus.Unhealthy, [ReadyTag], CheckTimeout)
            .Add(new HealthCheckRegistration(
                "redis",
                serviceProvider => new RedisHealthCheck(serviceProvider.GetRequiredService<IConnectionMultiplexer>()),
                HealthStatus.Unhealthy,
                [ReadyTag],
                CheckTimeout))
            .Add(new HealthCheckRegistration(
                "rabbitmq",
                serviceProvider => serviceProvider.GetRequiredService<RabbitMqHealthCheck>(),
                HealthStatus.Unhealthy,
                [ReadyTag],
                CheckTimeout));
    }

    /// <summary>
    /// <c>/health/live</c>: el proceso responde (sin dependencias). <c>/health/ready</c>: dependencias disponibles.
    /// Responden 200 si Healthy/Degraded y 503 si Unhealthy, con el detalle en JSON.
    /// </summary>
    public static IEndpointRouteBuilder MapErpHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = HealthResponseWriter.WriteAsync,
        }).AllowAnonymous();

        endpoints.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(ReadyTag),
            ResponseWriter = HealthResponseWriter.WriteAsync,
        }).AllowAnonymous();

        return endpoints;
    }

    /// <summary>
    /// Para procesos sin HTTP (Erp.Worker): ejecuta los checks <see cref="ReadyTag"/> periódicamente y registra en
    /// el log cada cambio de estado.
    /// </summary>
    public static IServiceCollection AddErpHealthCheckLogging(this IServiceCollection services)
    {
        services.Configure<HealthCheckPublisherOptions>(options =>
        {
            options.Delay = TimeSpan.FromSeconds(2);
            options.Period = TimeSpan.FromSeconds(30);
            options.Predicate = registration => registration.Tags.Contains(ReadyTag);
        });
        services.AddSingleton<IHealthCheckPublisher, LoggingHealthCheckPublisher>();
        return services;
    }

    private static string RequiredConnectionString(IConfiguration configuration, string name) =>
        configuration.GetConnectionString(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException(
                $"Falta la cadena de conexión 'ConnectionStrings:{name}' (appsettings o variable ConnectionStrings__{name}).");
}
