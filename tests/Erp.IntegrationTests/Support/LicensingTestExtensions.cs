using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Licensing;
using Erp.Modules.Platform.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Support;

internal static class LicensingTestExtensions
{
    /// <summary>Planes y flags del catálogo real en lugar de los de memoria de <see cref="Api.ApiFactory"/>.</summary>
    public static IServiceCollection AddRealLicensing(this IServiceCollection services)
    {
        services.RemoveAll<IEntitlements>();
        services.AddSingleton<IEntitlements>(sp => sp.GetRequiredService<CachedEntitlements>());
        services.RemoveAll<IFeatureFlags>();
        services.AddSingleton<IFeatureFlags>(sp => sp.GetRequiredService<CachedFeatureFlags>());
        return services;
    }
}
