using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Rates;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Issuing;
using Erp.Modules.Currencies.Application;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Currencies.Endpoints;
using Erp.Modules.Currencies.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Modules.Currencies;

/// <summary>Monedas habilitadas, tasas de cambio y conversión (ADR-0015).</summary>
public sealed class CurrenciesModule : IModule
{
    public const string ModuleName = "currencies";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CurrenciesDbContext>(configuration);
        services.AddScoped<ICurrencySettingsRepository, CurrencySettingsRepository>();
        services.AddScoped<IExchangeRateRepository, ExchangeRateRepository>();
        services.AddErpLocalization();
        services.AddScoped<CurrencySettings>();
        services.AddScoped<ExchangeRateAdministration>();
        services.AddScoped<ICurrenciesApi, CurrenciesApi>();
        services.AddScoped<ICurrencyConverter, CurrencyConverter>();
        services.AddScoped<IDocumentCurrencies, DocumentCurrencies>();
        services.TryAddScoped<IExchangeRateUsage, NoExchangeRateUsage>();
        services.AddScoped<RateImport>();
        services.AddScoped<CurrenciesQueries>();
        services.AddScoped<RateResponses>();
        AddCurrenciesPermissions(services);
        services.AddMenuItems(
            Name,
            typeof(CurrenciesModule).Assembly,
            new MenuItemDefinition("currencies.settings", 110, "coins")
            {
                Parent = MenuSections.Administration, Route = "/admin/currencies", Permission = CurrenciesPermissions.SettingsRead,
            },
            new MenuItemDefinition("currencies.rates", 120, "trending-up")
            {
                Parent = MenuSections.Administration, Route = "/admin/exchange-rates", Permission = CurrenciesPermissions.RatesRead,
            });
        AddRateFeed(services, configuration.GetSection(CurrenciesOptions.SectionName));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapCurrenciesEndpoints();

    private static void AddRateFeed(IServiceCollection services, IConfigurationSection section)
    {
        services.AddOptions<CurrenciesOptions>().Bind(section).ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<ProvidedRateWriter>();
        services.AddSingleton<RateFeed>();
        if (section.GetValue<bool>(nameof(CurrenciesOptions.SimulatedProvider)))
        {
            services.AddSingleton<IExchangeRateProvider, SimulatedRateProvider>();
        }

        if (section.GetSection(nameof(CurrenciesOptions.RateFeed)).GetValue<bool>(nameof(CurrenciesOptions.RateFeedSettings.Enabled)))
        {
            services.AddHostedService<RateFeedPolling>();
        }
    }

    private static void AddCurrenciesPermissions(IServiceCollection services)
    {
        string[] everyone =
        [
            DefaultRoles.Seller, DefaultRoles.Cashier, DefaultRoles.WarehouseKeeper, DefaultRoles.Purchasing, DefaultRoles.Accountant,
        ];
        services.AddPermissions(
            ModuleName,
            Permission(CurrenciesPermissions.SettingsRead, ModuleName, everyone),
            // Valen para todo el tenant: un rol limitado a una empresa no puede cambiarlas.
            Permission(CurrenciesPermissions.SettingsManage, ModuleName, []) with { AdministersTenant = true },
            Permission(CurrenciesPermissions.RatesRead, CurrencySettings.MultiCurrencyFeature, everyone),
            Permission(CurrenciesPermissions.RatesManage, CurrencySettings.MultiCurrencyFeature, [DefaultRoles.Accountant]));
    }

    private static PermissionDefinition Permission(string name, string planFeature, string[] roles) =>
        new(name, "permissions." + name, planFeature) { DefaultRoles = roles };
}
