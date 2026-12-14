using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Infrastructure;
using Erp.Modules.Rules.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Inventory;

/// <summary>Movimientos, saldos, lotes, series y reservas (ADR-0019).</summary>
public sealed class InventoryModule : IModule
{
    public const string ModuleName = "inventory";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<InventoryDbContext>(configuration);
        services.AddScoped<NegativeStockPolicy>();
        services.AddScoped<StockPreparation>();
        services.AddScoped<IStockLedger, StockLedger>();
        services.AddScoped<IStockReader, StockReader>();
        services.AddScoped<IInventoryApi, InventoryApi>();
        services.AddScoped<IProductStock, ProductStock>();
        services.AddRuleDefinitions(Name, NegativeStockRules.Definition);

        var section = configuration.GetSection(InventoryOptions.SectionName);
        services.AddOptions<InventoryOptions>().Bind(section)
            .Validate(o => o.ReservationExpiry.IntervalSeconds is >= 5 and <= 3600).ValidateOnStart();
        services.AddSingleton<ReservationExpiry>();
        if (section.GetSection(nameof(InventoryOptions.ReservationExpiry)).GetValue<bool>(nameof(InventoryOptions.ReservationExpirySettings.Enabled)))
        {
            services.AddHostedService<ReservationExpiryPolling>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}
