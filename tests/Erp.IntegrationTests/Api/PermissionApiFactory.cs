using System.Collections.Concurrent;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Api;

/// <summary>
/// Erp.Api con un módulo de prueba ("testing") que declara permisos y endpoints, y asignaciones en memoria en lugar
/// del módulo de plataforma.
/// </summary>
public class PermissionApiFactory : ApiFactory
{
    private readonly Action<IEndpointRouteBuilder>? _extraEndpoints;

    public PermissionApiFactory()
    {
    }

    protected PermissionApiFactory(Action<IEndpointRouteBuilder> extraEndpoints) => _extraEndpoints = extraEndpoints;

    public InMemoryAccess Access { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        var module = new TestingModule(_extraEndpoints);
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        var discovered = (IReadOnlyList<IModule>)services.Single(d => d.ServiceType == typeof(IReadOnlyList<IModule>)).ImplementationInstance!;
        services.RemoveAll<IReadOnlyList<IModule>>();
        services.AddSingleton<IReadOnlyList<IModule>>([.. discovered, module]);

        services.RemoveAll<IPermissionResolver>();
        services.RemoveAll<IPlanEntitlements>();
        services.AddSingleton<IPermissionResolver>(Access);
        services.AddSingleton<IPlanEntitlements>(Access);
    }
}

/// <summary>Api con endpoints adicionales mal declarados, para probar que no arranca.</summary>
public sealed class MisconfiguredApiFactory(Action<IEndpointRouteBuilder> extraEndpoints) : PermissionApiFactory(extraEndpoints);

internal sealed class TestingModule(Action<IEndpointRouteBuilder>? extraEndpoints) : IModule
{
    public const string PlanFeature = "testing";
    public const string WidgetsRead = "testing.widgets.read";
    public const string StockRead = "testing.stock.read";
    public const string WidgetsRoute = "/api/v1/testing/widgets";

    public string Name => "testing";

    public static string StockRoute(Guid warehouseId) => $"/api/v1/testing/warehouses/{warehouseId}/stock";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddPermissions(Name,
            new PermissionDefinition(WidgetsRead, "permissions.testing.widgets.read", PlanFeature),
            new PermissionDefinition(StockRead, "permissions.testing.stock.read", PlanFeature));

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/testing");
        group.MapGet("/widgets", () => Results.Ok("widgets")).RequirePermission(WidgetsRead);
        group.MapGet("/warehouses/{warehouseId:guid}/stock", (Guid warehouseId) => Results.Ok(warehouseId))
            .RequirePermission(StockRead, DataScopeKind.Warehouse, "warehouseId");
        extraEndpoints?.Invoke(endpoints);
    }
}

/// <summary>Roles y plan en memoria, por tenant y usuario (sustituto del módulo de plataforma).</summary>
public sealed class InMemoryAccess : IPermissionResolver, IPlanEntitlements
{
    private readonly ConcurrentDictionary<(Guid Tenant, Guid User), List<PermissionGrant>> _grants = new();
    private readonly ConcurrentDictionary<(Guid Tenant, string Feature), bool> _features = new();

    public void Grant(Guid tenantId, Guid userId, string permission, DataScopeRef? scope = null) =>
        _grants.GetOrAdd((tenantId, userId), _ => []).Add(new PermissionGrant(permission, scope));

    public void EnableFeature(Guid tenantId, string feature) => _features[(tenantId, feature)] = true;

    public Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<PermissionGrant>>(
            _grants.TryGetValue((tenantId, userId), out var grants) ? [.. grants] : []);

    public Task<bool> HasFeatureAsync(Guid tenantId, string feature, CancellationToken cancellationToken) =>
        Task.FromResult(_features.ContainsKey((tenantId, feature)));
}
