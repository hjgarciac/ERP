using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Issuing;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Endpoints;
using Erp.Modules.Organization.Infrastructure;
using Erp.Modules.Rules.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Organization;

/// <summary>Empresas, sucursales, almacenes y numeración de documentos (ADR-0016).</summary>
public sealed class OrganizationModule : IModule
{
    public const string ModuleName = "organization";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<OrganizationDbContext>(configuration);
        services.AddScoped<IStructureRepository, StructureRepository>();
        services.AddScoped<INumberingSeriesRepository, NumberingSeriesRepository>();
        services.AddScoped<IScopeTreeSource, ScopeTreeSource>();
        services.AddErpLocalization();
        services.AddSingleton<InstalledPackages>();
        services.AddScoped<AvailablePackages>();
        services.AddScoped<ICompanyProfiles, CompanyProfiles>();
        services.AddScoped<StructureAdministration>();
        services.AddScoped<SeriesAdministration>();
        services.AddScoped<OrganizationQueries>();
        services.AddScoped<OrganizationContextReader>();
        services.AddSingleton<DocumentTypeCatalog>();
        services.AddScoped<NumberingSelector>();
        services.AddScoped<INumberingService, NumberingService>();
        services.AddScoped<IOrganizationDirectory, OrganizationDirectory>();
        services.AddScoped<IDocumentNumbering, DocumentNumbering>();
        services.AddScoped<IBranchCalendar, BranchCalendar>();
        services.AddScoped<ITaxAttributeSource, BranchTaxAttributes>();
        services.AddRuleDefinitions(Name, NumberingRules.Definition);
        AddOrganizationPermissions(services);

        // Después de AddPermissions, que deja la versión sin jerarquía: rige la última que se registra.
        services.AddScoped<IScopeResolver, OrganizationScopeResolver>();
        services.AddMenuItems(
            Name,
            typeof(OrganizationModule).Assembly,
            MenuItem("organization.companies", 80, "building", "/admin/companies", OrganizationPermissions.StructureRead),
            MenuItem("organization.warehouses", 85, "warehouse", "/admin/warehouses", OrganizationPermissions.StructureRead),
            MenuItem("organization.numbering", 90, "hash", "/admin/numbering", OrganizationPermissions.NumberingRead));
        AddOptions(services, configuration.GetSection(OrganizationOptions.SectionName));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapOrganizationEndpoints();

    private static void AddOptions(IServiceCollection services, IConfigurationSection section)
    {
        services.AddOptions<OrganizationOptions>().Bind(section).ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<NumberingWatch>();
        services.AddSingleton<NumberingAlerts>();
        if (section.GetValue<bool>(nameof(OrganizationOptions.SampleDocumentTypes)))
        {
            services.AddDocumentTypes(
                ModuleName,
                new DocumentTypeDefinition("organization.sample_invoice"),
                new DocumentTypeDefinition("organization.sample_receipt"));
        }

        if (section.GetSection(nameof(OrganizationOptions.NumberingAlerts)).GetValue<bool>(nameof(OrganizationOptions.NumberingAlertsSettings.Enabled)))
        {
            services.AddHostedService<NumberingAlertsPolling>();
        }
    }

    private static void AddOrganizationPermissions(IServiceCollection services)
    {
        string[] everyone =
        [
            DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.WarehouseKeeper, DefaultRoles.Purchasing, DefaultRoles.Accountant,
        ];
        services.AddPermissions(
            ModuleName,
            Permission(OrganizationPermissions.StructureRead, everyone),
            // Crear empresas es ampliar el tenant: un rol limitado a una no puede hacerlo.
            Permission(OrganizationPermissions.CompaniesManage, []) with { AdministersTenant = true },
            Permission(OrganizationPermissions.BranchesManage, []),
            Permission(OrganizationPermissions.WarehousesManage, []),
            Permission(OrganizationPermissions.LocationsManage, [DefaultRoles.WarehouseKeeper]),
            Permission(OrganizationPermissions.NumberingRead, [DefaultRoles.Accountant]),
            Permission(OrganizationPermissions.NumberingManage, [DefaultRoles.Accountant]));
    }

    private static PermissionDefinition Permission(string name, string[] roles) =>
        new(name, "permissions." + name, ModuleName) { DefaultRoles = roles };

    private static MenuItemDefinition MenuItem(string code, int order, string icon, string route, string permission) =>
        new(code, order, icon) { Parent = MenuSections.Administration, Route = route, Permission = permission };
}
