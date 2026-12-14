using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Inventory.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Inventory;

/// <summary>Movimientos, saldos, lotes, series y reservas (ADR-0019).</summary>
public sealed class InventoryModule : IModule
{
    public const string ModuleName = "inventory";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddModuleDbContext<InventoryDbContext>(configuration);

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}
