using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Contracts.Tenants;
using Erp.Modules.Platform.Endpoints;
using Erp.Modules.Platform.Infrastructure;
using Erp.Modules.Platform.Infrastructure.Idempotency;
using Erp.Modules.Platform.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Modules.Platform;

/// <summary>
/// Plataforma: catálogo de tenants y shards (base <c>erp_catalog</c>), resolución tenant → shard para el resto del
/// sistema y alta de tenants de prueba.
/// </summary>
public sealed class PlatformModule : IModule
{
    /// <summary>Nombre de aplicación de Data Protection: Api, Worker y Migrator deben compartir claves.</summary>
    public const string DataProtectionApplicationName = "erp";

    public string Name => "platform";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(PlatformOptions.SectionName);
        services.AddOptions<PlatformOptions>().Bind(section).ValidateDataAnnotations().ValidateOnStart();
        services.AddCatalogDbContext<PlatformDbContext>(configuration);
        services.AddMemoryCache();

        var dataProtection = services.AddDataProtection().SetApplicationName(DataProtectionApplicationName);
        if (section.GetSection("DataProtection")["KeysPath"] is { Length: > 0 } keysPath)
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

        services.TryAddSingleton<ConnectionStringProtector>();
        services.AddScoped<CatalogTenantShardResolver>();
        services.RemoveAll<ITenantShardResolver>();
        services.AddScoped<ITenantShardResolver>(sp => sp.GetRequiredService<CatalogTenantShardResolver>());
        services.AddScoped<ITenantResolutionCache>(sp => sp.GetRequiredService<CatalogTenantShardResolver>());
        services.AddScoped<ITenantDatabaseDirectory, TenantDatabaseDirectory>();

        services.AddScoped<ITenantRepository, TenantRepository>();
        services.AddScoped<IPlatformTenantsApi, PlatformTenantsApi>();
        services.AddScoped<TestTenantProvisioner>();
        services.AddScoped<IIdempotencyStore, CatalogIdempotencyStore>();
        services.AddHttpClient<IIdentityProvisioning, KeycloakIdentityProvisioning>(client => client.Timeout = TimeSpan.FromSeconds(15));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapPlatformEndpoints();
}
