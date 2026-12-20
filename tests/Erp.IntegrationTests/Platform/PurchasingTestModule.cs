using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Parameters;
using Erp.IntegrationTests.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Platform;

/// <summary>
/// Extras de prueba del módulo de compras: con el código del catálogo de planes, un permiso, un flag,
/// parámetros e ítems de menú (bajo la sección del módulo real), para probar el licenciamiento de extremo a extremo con
/// permisos, flags y parámetros que el módulo real no tiene.
/// </summary>
internal sealed class PurchasingTestModule : IModule
{
    public const string ModuleName = "purchasing";
    public const string OrdersRead = "purchasing.orders.read";
    public const string LotsRead = "purchasing.lots.read";
    public const string OrdersItem = "purchasing.test_orders";
    public const string LotsItem = "purchasing.test_lots";
    public const string OrdersRoute = "/api/v1/purchasing/test-orders";
    public const string LotsRoute = "/api/v1/purchasing/test-lots";
    public const string SuggestionsRoute = "/api/v1/purchasing/test-suggestions";

    public static readonly FeatureFlagDefinition Suggestions = new("purchasing.suggestions", "flags.purchasing.suggestions");

    public static readonly Parameter<int> MaxLines =
        ParameterDefinition.WholeNumber("purchasing.orders.max_lines", 100, ParameterLevel.Branch, minimum: 1, maximum: 1000);

    public static readonly Parameter<bool> ApprovalRequired =
        ParameterDefinition.Boolean("purchasing.orders.approval_required", false, ParameterLevel.Company);

    public string Name => ModuleName;

    public static void AddTo(IServiceCollection services)
    {
        var module = new PurchasingTestModule();
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        TestingModule.Discover(services, module);
    }

    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services
            .AddPermissions(
                Name,
                new PermissionDefinition(OrdersRead, "permissions.purchasing.orders.read", ModuleName),
                new PermissionDefinition(LotsRead, "permissions.purchasing.lots.read", "lots_serials"))
            .AddFeatureFlags(Name, Suggestions)
            .AddParameters(Name, MaxLines, ApprovalRequired)
            .AddMenuItems(
                Name,
                typeof(PurchasingTestModule).Assembly,
                new MenuItemDefinition(OrdersItem, 10, "shopping-cart")
                {
                    Parent = "purchasing.section", Route = "/purchasing/test-orders", Permission = OrdersRead,
                },
                new MenuItemDefinition(LotsItem, 20, "boxes")
                {
                    Parent = "purchasing.section", Route = "/purchasing/test-lots", Permission = LotsRead, Feature = "lots_serials",
                });

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(OrdersRoute, () => Results.Ok("orders")).RequirePermission(OrdersRead);
        endpoints.MapGet(LotsRoute, () => Results.Ok("lots")).RequirePermission(LotsRead);
        endpoints.MapGet(SuggestionsRoute, () => Results.Ok("suggestions")).RequirePermission(OrdersRead).RequireFeatureFlag(Suggestions);
    }
}
