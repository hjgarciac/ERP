using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Menu;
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
    /// <summary>Funcionalidad del plan que habilita el módulo.</summary>
    public const string PlanFeature = "catalog";

    public string Name => "catalog";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CatalogDbContext>(configuration);
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<ICatalogProductsApi, CatalogProductsApi>();
        services.AddPermissions(Name,
            new PermissionDefinition(CatalogPermissions.ProductsRead, "permissions.catalog.products.read", PlanFeature)
            {
                DefaultRoles = [DefaultRoles.Seller, DefaultRoles.WarehouseKeeper, DefaultRoles.Purchasing, DefaultRoles.Accountant],
            },
            new PermissionDefinition(CatalogPermissions.ProductsWrite, "permissions.catalog.products.write", PlanFeature)
            {
                DefaultRoles = [DefaultRoles.Purchasing],
            });
        services.AddMenuItems(
            Name,
            typeof(CatalogModule).Assembly,
            new MenuItemDefinition("catalog.section", 100, "package"),
            new MenuItemDefinition("catalog.products", 10, "package")
            {
                Parent = "catalog.section", Route = "/catalog/products", Permission = CatalogPermissions.ProductsRead,
            });
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapCatalogEndpoints();
}
