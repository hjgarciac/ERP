using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Modules.Localization;

/// <summary>
/// Aplica a cada empresa los datos del paquete de país que tiene activo (ADR-0028). No conoce ningún país: solo lee los paquetes
/// instalados.
/// </summary>
public sealed class LocalizationModule : IModule
{
    public const string ModuleName = "localization";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<LocalizationDbContext>(configuration);
        services.AddErpDocuments();
        services.AddErpLocalization();
        services.AddScoped<IPackageStore, PackageStore>();
        services.AddScoped<IPackageSeeder, PackageSeeder>();
        services.AddScoped<ITaxAttributeSource, PackageTaxAttributes>();
        services.RemoveAll<IPrintTemplateProvider>();
        services.AddScoped<IPrintTemplateProvider, SeededPrintTemplates>();
        AddFiscal(services, configuration.GetSection(FiscalOptions.SectionName));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Sin rutas: el paquete se activa en la empresa (módulo de organización) y aquí se entra por la cola.
    }

    /// <summary>Conexión con el proveedor y transmisión de documentos electrónicos (ADR-0030).</summary>
    private static void AddFiscal(IServiceCollection services, IConfigurationSection section)
    {
        services.AddOptions<FiscalOptions>().Bind(section)
            .Validate(o => o.IsValid, $"La sección {FiscalOptions.SectionName} no es válida.")
            .ValidateOnStart();
        services.AddScoped<IFiscalStore, FiscalStore>();
        services.AddSingleton<IFiscalSecretProtector, FiscalSecretProtector>();
        services.AddScoped<FiscalConnectionOpener>();
        services.AddScoped<FiscalConnections>();
        services.AddScoped<FiscalDocumentReader>();
        services.AddScoped<FiscalSubmissions>();
        services.AddScoped<FiscalStep>();
        services.AddSingleton<FiscalTransmitter>();
        services.AddScoped<IDocumentTransitionEffect, CancelSubmissionEffect>();
        if (section.GetValue<bool>(nameof(FiscalOptions.Enabled)))
        {
            services.AddHostedService<FiscalPolling>();
        }
    }
}
