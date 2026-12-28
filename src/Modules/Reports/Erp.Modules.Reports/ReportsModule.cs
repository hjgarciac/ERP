using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.DataTransfer;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Reports.Application;
using Erp.Modules.Reports.Contracts;
using Erp.Modules.Reports.Endpoints;
using Erp.Modules.Reports.Infrastructure;
using Erp.Modules.Reports.Infrastructure.DataTransfer;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Reports;

/// <summary>Reportes operativos sobre la réplica de lectura, resúmenes diarios que los hacen rápidos y tablero inicial (ADR-0032).</summary>
public sealed class ReportsModule : IModule
{
    public const string ModuleName = "reports";

    private const string Section = "reports.section";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<ReportsDbContext>(configuration);
        services.AddScopedForMessageHandlers<IPendingDays, PendingDays>();
        services.AddScoped<SummaryRefresher>();
        services.AddScoped<ISummaryRefresher>(sp => sp.GetRequiredService<SummaryRefresher>());
        services.AddScoped<IReportSummaries>(sp => sp.GetRequiredService<SummaryRefresher>());
        services.AddScoped<ReportScopes>();
        services.AddScoped<ReportNames>();
        services.AddScoped<SummaryReports>();
        services.AddScoped<ReportQueries>();
        services.AddExport<SalesReportExport>(Name, SalesReportExport.Definition);
        services.AddExport<ReceivablesAgingExport>(Name, ReceivablesAgingExport.Definition);
        services.AddExport<PayablesAgingExport>(Name, PayablesAgingExport.Definition);
        services.AddExport<ValuationExport>(Name, ValuationExport.Definition);
        services.AddExport<MovementsExport>(Name, MovementsExport.Definition);
        services.AddExport<TurnoverExport>(Name, TurnoverExport.Definition);
        services.AddExport<ReplenishmentExport>(Name, ReplenishmentExport.Definition);
        services.AddExport<FiscalStatusExport>(Name, FiscalStatusExport.Definition);
        services.AddExport<CommissionsExport>(Name, CommissionsExport.Definition);
        services.AddExport<CommissionMovementsExport>(Name, CommissionMovementsExport.Definition);
        services.AddPermissions(
            Name,
            Permission(
                ReportsPermissions.DashboardRead, DefaultRoles.Seller, DefaultRoles.WarehouseKeeper, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(ReportsPermissions.SalesRead, DefaultRoles.Seller, DefaultRoles.Accountant),
            Permission(ReportsPermissions.ReceivableRead, DefaultRoles.Seller, DefaultRoles.Accountant),
            Permission(ReportsPermissions.PayableRead, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(ReportsPermissions.InventoryRead, DefaultRoles.WarehouseKeeper, DefaultRoles.Purchasing, DefaultRoles.Accountant),
            Permission(ReportsPermissions.FiscalRead, DefaultRoles.Accountant),
            Permission(ReportsPermissions.CommissionRead, DefaultRoles.Accountant));
        services.AddMenuItems(
            Name,
            typeof(ReportsModule).Assembly,
            new MenuItemDefinition(Section, 300, "gauge"),
            Item("reports.sales", 10, "trending-up", "/reports/sales", ReportsPermissions.SalesRead),
            Item("reports.commissions", 15, "percent", "/reports/commissions", ReportsPermissions.CommissionRead),
            Item("reports.receivables_aging", 20, "hand-coins", "/reports/receivables-aging", ReportsPermissions.ReceivableRead),
            Item("reports.payables_aging", 30, "file-clock", "/reports/payables-aging", ReportsPermissions.PayableRead),
            Item("reports.stock_valuation", 40, "boxes", "/reports/stock-valuation", ReportsPermissions.InventoryRead),
            Item("reports.stock_movements", 50, "list-tree", "/reports/stock-movements", ReportsPermissions.InventoryRead),
            Item("reports.turnover", 60, "workflow", "/reports/turnover", ReportsPermissions.InventoryRead),
            Item("reports.replenishment", 70, "clipboard-list", "/reports/replenishment", ReportsPermissions.InventoryRead),
            Item("reports.fiscal_documents", 80, "file-text", "/reports/fiscal-documents", ReportsPermissions.FiscalRead));

        var section = configuration.GetSection(ReportsOptions.SectionName);
        services.AddOptions<ReportsOptions>().Bind(section)
            .Validate(o => o.Summaries is { IntervalSeconds: >= 1 and <= 3600, TenantBudgetSeconds: >= 1 and <= 3600 })
            .ValidateOnStart();
        if (section.GetSection(nameof(ReportsOptions.Summaries)).GetValue<bool>(nameof(ReportsOptions.SummariesOptions.Enabled)))
        {
            services.AddPendingTenants<SummaryPolling>(SummaryRefresher.PendingSql);
            services.AddHostedService<SummaryPolling>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapReportsEndpoints();

    private static MenuItemDefinition Item(string code, int order, string icon, string route, string permission) =>
        new(code, order, icon) { Parent = Section, Route = route, Permission = permission };

    private static PermissionDefinition Permission(string code, params string[] roles) =>
        new(code, "permissions." + code, ModuleName) { DefaultRoles = roles };
}
