using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Application.Flags;
using Erp.Modules.Platform.Application.Menu;
using Erp.Modules.Platform.Application.Parameters;
using Erp.Modules.Platform.Application.Subscriptions;
using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Application.Usage;
using Erp.Modules.Platform.Contracts.Menu;
using Erp.Modules.Platform.Contracts.Tenants;
using Erp.Modules.Platform.Endpoints;
using Erp.Modules.Platform.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Modules.Platform;

/// <summary>
/// Plataforma: catálogo de tenants y shards (base <c>erp_catalog</c>), resolución tenant → shard para el resto del
/// sistema, planes y derechos, feature flags, medición de uso, parámetros (ADR-0012) y menú (ADR-0013).
/// </summary>
public sealed class PlatformModule : IModule
{
    /// <summary>Nombre de aplicación de Data Protection: Api, Worker y Migrator deben compartir claves.</summary>
    public const string DataProtectionApplicationName = "erp";

    public const string ModuleName = "platform";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(PlatformOptions.SectionName);
        services.AddOptions<PlatformOptions>().Bind(section).ValidateDataAnnotations().ValidateOnStart();
        services.AddCatalogDbContext<PlatformDbContext>(configuration);
        services.AddModuleDbContext<PlatformTenantDbContext>(configuration);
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
        services.AddScoped<IActiveTenants, ActiveTenants>();

        services.AddScoped<ITenantRepository, TenantRepository>();
        services.AddScoped<IPlatformTenantsApi, PlatformTenantsApi>();
        services.AddScoped<ITenantAdministratorInviter, TenantAdministratorInviter>();
        services.AddScoped<TestTenantProvisioner>();

        AddLicensing(services);
        AddFlags(services);
        AddUsage(services);
        AddTenantParameters(services);
        AddMenu(services);
        services.AddPermissions(
            Name,
            Permission(PlatformPermissions.ParametersRead),
            Permission(PlatformPermissions.ParametersManage),
            Permission(PlatformPermissions.UsageRead),
            Permission(PlatformPermissions.MenuManage));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapPlatformEndpoints();

    private static void AddLicensing(IServiceCollection services)
    {
        services.AddScoped<IPlanCatalogReader, PlanCatalogReader>();
        services.AddScoped<ITenantContracts, TenantContracts>();
        services.AddScoped<ITenantQueries, TenantQueries>();
        services.AddScoped<TenantSubscriptions>();
        services.AddSingleton<CachedEntitlements>();
        services.AddSingleton<IEntitlementsCache>(sp => sp.GetRequiredService<CachedEntitlements>());
        services.RemoveAll<IEntitlements>();
        services.AddSingleton<IEntitlements>(sp => sp.GetRequiredService<CachedEntitlements>());
    }

    private static void AddFlags(IServiceCollection services)
    {
        services.AddFeatureFlags(ModuleName, PlatformFlags.TenantUsage);
        services.AddScoped<IFlagRolloutRepository, FlagRolloutRepository>();
        services.AddScoped<FeatureFlagAdministration>();
        services.AddSingleton<CachedFeatureFlags>();
        services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<CachedFeatureFlags>());
        services.RemoveAll<IFeatureFlags>();
        services.AddSingleton<IFeatureFlags>(sp => sp.GetRequiredService<CachedFeatureFlags>());
    }

    private static void AddUsage(IServiceCollection services)
    {
        services.AddScoped<IUsageLedger, UsageLedger>();
        services.AddScopedForMessageHandlers<IUsageRecorder, UsageRecorder>();
        services.AddScoped<UsageReport>();
    }

    private static void AddTenantParameters(IServiceCollection services)
    {
        services.AddParameters(ModuleName, PlatformParameters.UsageAlertPercentage);
        services.AddScoped<IParameterValueRepository, ParameterValueRepository>();
        services.AddSingleton<IParameterCache, ParameterCache>();
        services.AddScoped<IParameters, TenantParameters>();
        services.AddScoped<ParameterAdministration>();
    }

    private static void AddMenu(IServiceCollection services)
    {
        services.AddMenuItems(
            ModuleName,
            typeof(PlatformModule).Assembly,
            new MenuItemDefinition(MenuSections.General, 10, "layout-grid"),
            new MenuItemDefinition(MenuSections.Administration, 900, "building") { CanHide = false },
            new MenuItemDefinition(MenuSections.Account, 1000, "user-round"),
            new MenuItemDefinition("platform.home", 10, "house") { Parent = MenuSections.General, Route = "/" },
            // Sin permiso propio: la pantalla solo ofrece las importaciones y listas que el usuario puede usar (ADR-0021).
            new MenuItemDefinition("platform.data_transfer", 900, "file-spreadsheet") { Parent = MenuSections.General, Route = "/data-transfer" },
            new MenuItemDefinition("platform.parameters", 110, "sliders-horizontal")
            {
                Parent = MenuSections.Administration, Route = "/admin/parameters", Permission = PlatformPermissions.ParametersRead,
            },
            new MenuItemDefinition("platform.menu", 120, "list-tree")
            {
                Parent = MenuSections.Administration, Route = "/admin/menu", Permission = PlatformPermissions.MenuManage, CanHide = false,
            },
            new MenuItemDefinition("platform.usage", 130, "gauge")
            {
                Parent = MenuSections.Administration,
                Route = "/admin/usage",
                Permission = PlatformPermissions.UsageRead,
                Flag = PlatformFlags.TenantUsage,
            },
            new MenuItemDefinition("platform.settings", 30, "settings") { Parent = MenuSections.Account, Route = "/settings" });
        services.AddScoped<IMenuItemReader, MenuItemReader>();
        services.AddScoped<IMenuOverrideRepository, MenuOverrideRepository>();
        services.AddScoped<IMenuShortcutStore, MenuShortcutStore>();
        services.AddScoped<IMenuCatalogSync, MenuCatalogSync>();
        services.AddScoped<UserMenu>();
        services.AddScoped<MenuAdministration>();
    }

    private static PermissionDefinition Permission(string name) =>
        new(name, "permissions." + name, ModuleName) { AdministersTenant = true };
}
