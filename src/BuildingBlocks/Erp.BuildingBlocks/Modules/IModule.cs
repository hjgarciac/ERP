using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.BuildingBlocks.Modules;

/// <summary>
/// Punto de entrada de un módulo de negocio. El host descubre las implementaciones por convención
/// (ensamblados <c>Erp.Modules.*</c> y paquetes de país <c>Erp.Localization.*</c>) y las registra; no las referencia por tipo.
/// </summary>
public interface IModule
{
    /// <summary>Nombre corto del módulo (p. ej. <c>catalog</c>); se usa en rutas, esquema de BD y logs.</summary>
    string Name { get; }

    void RegisterServices(IServiceCollection services, IConfiguration configuration);

    void MapEndpoints(IEndpointRouteBuilder endpoints);
}
