using Erp.BuildingBlocks.Accounting;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Endpoints;
using Erp.Modules.Inventory.Infrastructure;
using Erp.Modules.Inventory.Infrastructure.DataTransfer;
using Erp.Modules.Rules.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Inventory;

/// <summary>Movimientos, saldos, lotes, series, reservas, costo promedio, kardex y documentos de inventario (ADR-0019, ADR-0020).</summary>
public sealed class InventoryModule : IModule
{
    public const string ModuleName = "inventory";

    private const string Section = "inventory.section";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<InventoryDbContext>(configuration);
        services.AddScoped<NegativeStockPolicy>();
        services.AddScoped<StockPreparation>();
        services.AddScoped<IStockLedger, StockLedger>();
        services.AddScoped<IStockReader, StockReader>();
        services.AddAccountingSource<InventoryAccountingSource>();
        services.AddScoped<IInventoryApi, InventoryApi>();
        services.AddScoped<IProductStock, ProductStock>();
        services.AddScoped<InventoryQueries>();
        services.AddScoped<StockLevels>();
        services.AddScoped<IStockSummarySource, StockSummarySource>();
        services.AddScoped<IReplenishmentReport, ReplenishmentReport>();
        services.AddScoped<DocumentQueries>();
        services.AddScoped<IInventoryDocuments, InventoryDocuments>();
        services.AddScoped<ICountSheets, CountSheets>();
        services.AddScoped<IPeriodClosing, PeriodClosing>();
        services.AddScoped<ICostRecalculator, CostRecalculator>();
        services.AddScoped<StockAdjustments>();
        services.AddScoped<StockCounts>();
        services.AddScoped<StockTransfers>();
        services.AddScoped<InventoryPeriods>();
        services.AddImport<OpeningBalanceImport>(Name, OpeningBalanceImport.Definition);
        services.AddExport<StockExport>(Name, StockExport.Definition);
        services.AddExport<KardexExport>(Name, KardexExport.Definition);
        services.AddRuleDefinitions(Name, NegativeStockRules.Definition);
        services.AddParameters(Name, InventoryParameters.All);
        services.AddApprovableResources(Name, new ApprovableResource(StockAdjustments.SourceType, "approvables.inventory.adjustment"));
        services.AddPermissions(
            Name,
            Permission(InventoryPermissions.StockRead, DefaultRoles.Seller, DefaultRoles.WarehouseKeeper, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(InventoryPermissions.StockLevelManage, DefaultRoles.WarehouseKeeper, DefaultRoles.Purchasing),
            Permission(InventoryPermissions.KardexRead, DefaultRoles.WarehouseKeeper, DefaultRoles.Accountant),
            Permission(InventoryPermissions.AdjustmentCreate, DefaultRoles.WarehouseKeeper, DefaultRoles.Accountant),
            Permission(InventoryPermissions.AdjustmentApprove, DefaultRoles.Accountant),
            Permission(InventoryPermissions.CountManage, DefaultRoles.WarehouseKeeper),
            Permission(InventoryPermissions.CountCapture, DefaultRoles.WarehouseKeeper),
            Permission(InventoryPermissions.TransferDispatch, DefaultRoles.WarehouseKeeper),
            Permission(InventoryPermissions.TransferReceive, DefaultRoles.WarehouseKeeper),
            Permission(InventoryPermissions.OpeningBalanceImport, DefaultRoles.Accountant),
            Permission(InventoryPermissions.PeriodClose, DefaultRoles.Accountant),

            // Permiso especial: ningún rol lo trae; el administrador lo asigna a quien deba tenerlo.
            Permission(InventoryPermissions.PeriodReopen));
        services.AddMenuItems(
            Name,
            typeof(InventoryModule).Assembly,
            new MenuItemDefinition(Section, 200, "warehouse"),
            new MenuItemDefinition("inventory.stock", 10, "boxes")
            {
                Parent = Section, Route = "/inventory/stock", Permission = InventoryPermissions.StockRead,
            },
            new MenuItemDefinition("inventory.stock_levels", 15, "gauge")
            {
                Parent = Section, Route = "/inventory/stock-levels", Permission = InventoryPermissions.StockRead,
            },
            new MenuItemDefinition("inventory.kardex", 20, "list")
            {
                Parent = Section, Route = "/inventory/kardex", Permission = InventoryPermissions.KardexRead,
            },
            new MenuItemDefinition("inventory.adjustments", 30, "sliders")
            {
                Parent = Section, Route = "/inventory/adjustments", Permission = InventoryPermissions.AdjustmentCreate,
            },
            new MenuItemDefinition("inventory.counts", 40, "clipboard")
            {
                Parent = Section, Route = "/inventory/counts", Permission = InventoryPermissions.CountCapture,
            },
            new MenuItemDefinition("inventory.transfers", 50, "truck")
            {
                Parent = Section, Route = "/inventory/transfers", Permission = InventoryPermissions.TransferReceive,
            },
            new MenuItemDefinition("inventory.periods", 60, "lock")
            {
                Parent = Section, Route = "/inventory/periods", Permission = InventoryPermissions.PeriodClose,
            });

        var section = configuration.GetSection(InventoryOptions.SectionName);
        services.AddOptions<InventoryOptions>().Bind(section)
            .Validate(o => o.ReservationExpiry.IntervalSeconds is >= 5 and <= 3600)
            .Validate(o => o.CostRecalculation.IntervalSeconds is >= 5 and <= 3600)
            .ValidateOnStart();
        services.AddSingleton<ReservationExpiry>();
        services.AddPendingTenants<ReservationExpiry>(StockLedger.ExpiredSql);
        services.AddSingleton<CostRecalculation>();
        services.AddPendingTenants<CostRecalculation>(CostRecalculator.PendingSql);
        if (IsEnabled(section, nameof(InventoryOptions.ReservationExpiry)))
        {
            services.AddHostedService<ReservationExpiryPolling>();
        }

        if (IsEnabled(section, nameof(InventoryOptions.CostRecalculation)))
        {
            services.AddHostedService<CostRecalculationPolling>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapInventoryEndpoints();

    private static PermissionDefinition Permission(string code, params string[] roles) =>
        new(code, "permissions." + code, ModuleName) { DefaultRoles = roles };

    private static bool IsEnabled(IConfigurationSection section, string job) => section.GetSection(job).GetValue<bool>("Enabled");
}
