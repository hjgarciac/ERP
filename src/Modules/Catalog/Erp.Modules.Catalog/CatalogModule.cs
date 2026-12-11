using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Catalog.Application.Products;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Endpoints;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Catalog;

public sealed class CatalogModule : IModule
{
    public string Name => "catalog";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CatalogDbContext>(configuration);
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<ICatalogProductsApi, CatalogProductsApi>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapCatalogEndpoints();
}
