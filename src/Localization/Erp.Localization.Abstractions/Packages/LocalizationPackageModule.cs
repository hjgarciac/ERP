using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Translations;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Localization.Abstractions.Packages;

/// <summary>
/// Punto de entrada de un paquete de país. El host lo descubre por convención, como a los módulos (ensamblado
/// <c>Erp.Localization.{ISO}</c>). Solo puede aportar datos, textos y las extensiones de <see cref="LocalizationPackageBuilder"/>.
/// </summary>
public abstract class LocalizationPackageModule : IModule
{
    private readonly Lazy<LocalizationPackage> _package;

    protected LocalizationPackageModule() => _package = new(() => LocalizationPackage.Load(GetType().Assembly));

    public LocalizationPackage Package => _package.Value;

    public string Name => "localization." + Package.Manifest.Code;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddErpLocalization();
        services.AddSingleton(Package);
        services.AddTranslations(GetType().Assembly);
        Configure(new LocalizationPackageBuilder(services, Package.Manifest.Code, configuration));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Un paquete no tiene endpoints: extiende los de los módulos.
    }

    /// <summary>Declara las extensiones del paquete. Lo que no se declare usa la implementación genérica del núcleo.</summary>
    protected abstract void Configure(LocalizationPackageBuilder package);
}
