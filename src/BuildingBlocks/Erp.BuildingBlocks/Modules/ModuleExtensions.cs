using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.BuildingBlocks.Modules;

public static class ModuleExtensions
{
    /// <summary>Registra los servicios y validadores (FluentValidation) de cada módulo y deja la lista de módulos disponible en DI.</summary>
    public static IServiceCollection AddModules(
        this IServiceCollection services,
        IConfiguration configuration,
        IReadOnlyList<IModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        foreach (var module in modules)
        {
            module.RegisterServices(services, configuration);
            foreach (var validator in AssemblyScanner.FindValidatorsInAssembly(module.GetType().Assembly, includeInternalTypes: true))
            {
                services.TryAddSingleton(validator.InterfaceType, validator.ValidatorType);
            }
        }

        services.AddSingleton(modules);
        return services;
    }

    /// <summary>Mapea los endpoints de todos los módulos registrados con <see cref="AddModules"/>.</summary>
    public static IEndpointRouteBuilder MapModules(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        foreach (var module in endpoints.ServiceProvider.GetRequiredService<IReadOnlyList<IModule>>())
        {
            module.MapEndpoints(endpoints);
        }

        return endpoints;
    }
}
