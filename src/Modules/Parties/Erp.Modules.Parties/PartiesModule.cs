using Erp.Localization.Abstractions.Parties;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Translations;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Parties.Application;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Endpoints;
using Erp.Modules.Parties.Infrastructure;
using Erp.Modules.Parties.Infrastructure.DataTransfer;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Modules.Parties;

/// <summary>Maestro único de terceros: clientes, proveedores, empleados... (ADR-0017).</summary>
public sealed class PartiesModule : IModule
{
    public const string ModuleName = "parties";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PartiesDbContext>(configuration);
        services.AddScoped<IPartyRepository, PartyRepository>();
        services.AddScoped<PartyAccess>();
        services.AddScoped<PartyRoleChecks>();
        services.AddScoped<PartyAdministration>();
        services.AddScoped<PartyQueries>();
        services.AddScoped<PartyRoleReader>();
        services.AddScoped<IPartiesApi, PartiesApi>();
        services.AddSingleton<IPartyIdValidator, GenericPartyIdValidator>();
        services.AddSingleton<PartyIdCatalog>();
        services.AddErpLocalization();
        services.AddSingleton(sp => new PartyTaxAttributeCatalog(
            sp.GetServices<PartyTaxAttributeDefinition>().Concat(PartyTaxAttributeCatalog.FromPackages(sp.GetRequiredService<LocalizationRegistry>())),
            sp.GetRequiredService<TranslationCatalog>()));

        // El módulo que las implemente las registra sin más: la suya reemplaza a estas.
        services.TryAddScoped<IPartyCreditUsage, NoPartyCreditUsage>();
        services.TryAddScoped<IPriceListDirectory, NoPriceLists>();

        services.AddParameters(Name, PartiesParameters.Uniqueness);
        services.AddImport<PartyImport>(Name, PartyImport.Definition);
        services.AddExport<PartyExport>(Name, PartyExport.Definition);
        AddPartiesPermissions(services);
        services.AddMenuItems(
            Name,
            typeof(PartiesModule).Assembly,
            new MenuItemDefinition("parties.parties", 20, "contact")
            {
                Parent = MenuSections.General, Route = "/parties", Permission = PartiesPermissions.Read,
            });

        // TODO-LEGAL: de ejemplo y sin significado fiscal; los reales los define cada paquete de país.
        if (configuration.GetSection(PartiesOptions.SectionName).GetValue<bool>(nameof(PartiesOptions.SampleTaxAttributes)))
        {
            services.AddPartyTaxAttributes(
                new PartyTaxAttributeDefinition("sample.regime", "general", "simplified"),
                new PartyTaxAttributeDefinition("sample.activity"));
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapPartiesEndpoints();

    private static void AddPartiesPermissions(IServiceCollection services) =>
        services.AddPermissions(
            ModuleName,
            Permission(
                PartiesPermissions.Read, DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.WarehouseKeeper, DefaultRoles.Purchasing,
                DefaultRoles.Accountant),
            Permission(PartiesPermissions.Manage, DefaultRoles.Seller, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(PartiesPermissions.CreditManage, DefaultRoles.Accountant),
            Permission(PartiesPermissions.TaxAttributesManage, DefaultRoles.Accountant));

    private static PermissionDefinition Permission(string name, params string[] roles) =>
        new(name, "permissions." + name, ModuleName) { DefaultRoles = roles };
}
