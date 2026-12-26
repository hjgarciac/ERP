using Erp.BuildingBlocks.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Migrator;

public static class MigratorServiceCollectionExtensions
{
    /// <summary>Runner y opciones del migrador. Requiere los módulos registrados (AddModules).</summary>
    public static IServiceCollection AddErpMigrator(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MigratorSettings>()
            .Bind(configuration.GetSection(MigratorSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IIntegrationEventPublisher, SummaryEventsIgnored>();
        services.AddSingleton<MigrationRunner>();
        services.AddSingleton<DevelopmentTenantSeeder>();
        services.AddSingleton<DevelopmentStockSeeder>();
        services.AddSingleton<AdministratorLinker>();
        services.AddSingleton<PackageSeedRunner>();
        return services;
    }
}
