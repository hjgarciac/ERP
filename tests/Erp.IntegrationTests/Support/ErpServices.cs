using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Modules;
using Erp.Migrator;
using Erp.Modules.Catalog;
using Erp.Modules.Currencies;
using Erp.Modules.Identity;
using Erp.Modules.Inventory;
using Erp.Modules.Organization;
using Erp.Modules.Parties;
using Erp.Modules.Platform;
using Erp.Modules.Rules;
using Erp.Modules.Sales;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Support;

/// <summary>Contenedores de DI como los de los hosts (módulos reales), con configuración en memoria.</summary>
internal static class ErpServices
{
    public static IConfiguration Configuration(IDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    /// <summary>Servicios de aplicación (Api/Worker) sin HTTP: módulos, tenancy y catálogo.</summary>
    public static ServiceCollection Application(IConfiguration configuration, IDataProtectionProvider dataProtection)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(configuration);

        // Sin mensajería, mover existencias o vender no debe fallar; las pruebas que miran los eventos registran el suyo.
        services.AddSingleton<IIntegrationEventPublisher, SummaryEventsIgnored>();
        services.AddModules(configuration, [new CatalogModule(), new CurrenciesModule(), new IdentityModule(), new InventoryModule(), new Erp.Modules.Localization.LocalizationModule(), new OrganizationModule(), new PartiesModule(), new PlatformModule(), new RulesModule(), new SalesModule(), new Erp.Modules.Purchasing.PurchasingModule(), new Erp.Modules.Receivables.ReceivablesModule(), new Erp.Modules.Reports.ReportsModule(), new Erp.Localization.CO.ColombiaModule(), new Documents.DocumentsTestModule()]);
        // Mismas claves que quien cifró las cadenas de conexión de los shards.
        services.AddSingleton(dataProtection);
        return services;
    }

    /// <summary>Servicios de tools/Erp.Migrator.</summary>
    public static ServiceProvider Migrator(IConfiguration configuration, IDataProtectionProvider dataProtection)
    {
        var services = Application(configuration, dataProtection);
        services.AddErpMigrator(configuration);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }
}
