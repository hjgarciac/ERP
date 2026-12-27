using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Translations;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Catalog.Application;
using Erp.Modules.Catalog.Contracts.Prices;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Endpoints;
using Erp.Modules.Catalog.Infrastructure;
using Erp.Modules.Catalog.Infrastructure.DataTransfer;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Parties.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Modules.Catalog;

/// <summary>Productos, unidades de medida y listas de precios (ADR-0018).</summary>
public sealed class CatalogModule : IModule
{
    /// <summary>Funcionalidad del plan que habilita el módulo.</summary>
    public const string PlanFeature = "catalog";

    private const string Section = "catalog.section";

    public string Name => "catalog";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CatalogDbContext>(configuration);
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IPriceRepository, PriceRepository>();
        services.AddScoped<CatalogQueries>();
        services.AddScoped<UnitAdministration>();
        services.AddScoped<ProductAdministration>();
        services.AddScoped<PriceAdministration>();
        services.AddImport<ProductImport>(Name, ProductImport.Definition);
        services.AddImport<ProductUnitImport>(Name, ProductUnitImport.Definition);
        services.AddImport<PriceListItemImport>(Name, PriceListItemImport.Definition);
        services.AddExport<ProductExport>(Name, ProductExport.Definition);
        services.AddScoped<ICatalogProductsApi, CatalogProductsApi>();
        services.AddScoped<IPriceResolver, PriceResolver>();
        services.AddScoped<IPriceListDirectory, PriceListDirectory>();
        services.AddErpLocalization();
        services.AddSingleton(sp => new ProductTaxCategoryCatalog(
            sp.GetServices<ProductTaxCategoryDefinition>().Concat(ProductTaxCategoryCatalog.FromPackages(sp.GetRequiredService<LocalizationRegistry>())),
            sp.GetRequiredService<TranslationCatalog>()));

        // El módulo de inventario registra la suya sin más: reemplaza a esta.
        services.TryAddScoped<IProductStock, NoProductStock>();

        services.AddPermissions(
            Name,
            Permission(
                CatalogPermissions.ProductsRead, DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.WarehouseKeeper,
                DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(CatalogPermissions.ProductsWrite, DefaultRoles.Purchasing),
            Permission(CatalogPermissions.PricesRead, DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(CatalogPermissions.PricesWrite, DefaultRoles.Accountant));
        services.AddMenuItems(
            Name,
            typeof(CatalogModule).Assembly,
            new MenuItemDefinition(Section, 100, "package"),
            new MenuItemDefinition("catalog.products", 10, "package")
            {
                Parent = Section, Route = "/catalog/products", Permission = CatalogPermissions.ProductsRead,
            },
            new MenuItemDefinition("catalog.price_lists", 20, "tags")
            {
                Parent = Section, Route = "/catalog/price-lists", Permission = CatalogPermissions.PricesRead,
            },
            new MenuItemDefinition("catalog.units", 30, "ruler")
            {
                Parent = Section, Route = "/catalog/units", Permission = CatalogPermissions.ProductsRead,
            });

        // TODO-LEGAL: de ejemplo y sin significado fiscal; las reales las define cada paquete de país.
        if (configuration.GetSection(CatalogOptions.SectionName).GetValue<bool>(nameof(CatalogOptions.SampleTaxCategories)))
        {
            services.AddProductTaxCategories(
                new ProductTaxCategoryDefinition("sample.general"),
                new ProductTaxCategoryDefinition("sample.special"),
                new ProductTaxCategoryDefinition("sample.general", ProductTaxCategoryKind.Withholding));
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapCatalogEndpoints();

    private static PermissionDefinition Permission(string name, params string[] roles) =>
        new(name, "permissions." + name, PlanFeature) { DefaultRoles = roles };
}
