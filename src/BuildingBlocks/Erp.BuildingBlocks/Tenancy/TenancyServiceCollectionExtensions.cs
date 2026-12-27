using Erp.BuildingBlocks.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.BuildingBlocks.Tenancy;

public static class TenancyServiceCollectionExtensions
{
    /// <summary>
    /// Contexto de tenant scoped, opciones de conexión (<c>Tenancy:SessionMode</c>), fábrica de conexiones por shard y
    /// ejecutor de trabajos por tenant. Idempotente. El resolvedor del catálogo lo registra el módulo platform.
    /// </summary>
    public static IServiceCollection AddErpTenancy(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (services.Any(d => d.ServiceType == typeof(TenantContext)))
        {
            return services;
        }

        // Fábricas explícitas: Wolverine debe resolverlos del contenedor (un solo TenantContext por mensaje), no
        // construirlos en línea en el código que genera.
        services.AddScoped(_ => new TenantContext());
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<ITenantScopeInitializer>(sp => sp.GetRequiredService<TenantContext>());
        services.TryAddScoped<ITenantShardResolver, UnconfiguredTenantShardResolver>();
        services.AddOptions<TenantConnectionOptions>().Bind(configuration.GetSection(TenantConnectionOptions.SectionName));
        services.TryAddSingleton<ShardConnectionValidator>();
        services.TryAddScoped<ITenantConnectionFactory, TenantConnectionFactory>();
        services.AddOptions<ReportReadOptions>()
            .Bind(configuration.GetSection(ReportReadOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.TryAddScoped<IReportConnectionFactory, ReportConnectionFactory>();
        services.TryAddSingleton<TenantScopeFactory>();
        return services;
    }
}
