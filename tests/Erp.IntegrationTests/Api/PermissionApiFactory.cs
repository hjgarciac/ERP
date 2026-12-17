using System.Collections.Concurrent;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Licensing;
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
        TestingModule.AddTo(services, _extraEndpoints);

        services.RemoveAll<IPermissionResolver>();
        services.RemoveAll<IEntitlements>();
        services.AddSingleton<IPermissionResolver>(Access);
        services.AddSingleton<IEntitlements>(Access);

        // Sin base de datos no hay empresas ni sucursales: se quita la jerarquía real y queda la implementación por defecto.
        services.Remove(services.Last(d => d.ServiceType == typeof(IScopeResolver)));
    }
}

/// <summary>Api con endpoints adicionales mal declarados, para probar que no arranca.</summary>
public sealed class MisconfiguredApiFactory(Action<IEndpointRouteBuilder> extraEndpoints) : PermissionApiFactory(extraEndpoints);

internal sealed class TestingModule(Action<IEndpointRouteBuilder>? extraEndpoints) : IModule
{
    public const string PlanFeature = "testing";
    public const string WidgetsRead = "testing.widgets.read";
    public const string StockRead = "testing.stock.read";
    public const string DocumentsRead = "testing.documents.read";
    public const string DocumentsApprove = "testing.documents.approve";
    public const string DocumentType = "testing.document";
    public const string DocumentsRoute = "/api/v1/testing/documents";
    public const string WidgetsRoute = "/api/v1/testing/widgets";

    public string Name => "testing";

    public static string StockRoute(Guid warehouseId) => $"/api/v1/testing/warehouses/{warehouseId}/stock";

    /// <summary>Documentos de las sucursales que una prueba registre.</summary>
    public static ConcurrentDictionary<Guid, TestingDocument> Documents { get; } = new();

    public static void AddTo(IServiceCollection services, Action<IEndpointRouteBuilder>? extraEndpoints = null)
    {
        var module = new TestingModule(extraEndpoints);
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        Discover(services, module);
    }

    /// <summary>Añade un módulo de prueba a los que la Api encontró al arrancar, para que mapee sus endpoints.</summary>
    public static void Discover(IServiceCollection services, IModule module)
    {
        var discovered = (IReadOnlyList<IModule>)services.Single(d => d.ServiceType == typeof(IReadOnlyList<IModule>)).ImplementationInstance!;
        services.RemoveAll<IReadOnlyList<IModule>>();
        services.AddSingleton<IReadOnlyList<IModule>>([.. discovered, module]);
    }

    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddPermissions(Name,
            new PermissionDefinition(WidgetsRead, "permissions.testing.widgets.read", PlanFeature),
            new PermissionDefinition(StockRead, "permissions.testing.stock.read", PlanFeature),
            new PermissionDefinition(DocumentsRead, "permissions.testing.documents.read", PlanFeature),
            new PermissionDefinition(DocumentsApprove, "permissions.testing.documents.approve", PlanFeature))
            .AddApprovableResources(Name, new ApprovableResource(DocumentType, "approvables.testing.document"));

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/testing");
        group.MapGet("/widgets", () => Results.Ok("widgets")).RequirePermission(WidgetsRead);
        group.MapGet("/warehouses/{warehouseId:guid}/stock", (Guid warehouseId) => Results.Ok(warehouseId))
            .RequirePermission(StockRead, DataScopeKind.Warehouse, "warehouseId");
        // Como lo haría un módulo real: la lista filtra por sucursal y el detalle comprueba la del documento leído.
        group.MapGet("/documents", async (IAccessControl access, CancellationToken ct) =>
            {
                var allowed = await access.GetAllowedScopesAsync(DocumentsRead, DataScopeKind.Branch, ct);
                return Results.Ok(Documents.Values.AsQueryable().WhereInScope(allowed, d => d.BranchId).ToList());
            })
            .RequirePermissionInAnyScope(DocumentsRead);
        group.MapGet("/documents/{id:guid}", async (Guid id, IAccessControl access, CancellationToken ct) =>
            {
                var document = Documents[id];
                var result = await access.AuthorizeAsync(DocumentsRead, new DataScopeRef(DataScopeKind.Branch, document.BranchId), ct);
                return result.IsSuccess ? Results.Ok(document) : result.Error.ToProblem();
            })
            .RequirePermissionInAnyScope(DocumentsRead);
        // GET para no necesitar Idempotency-Key: solo informa de si podría aprobarlo.
        group.MapGet("/documents/{id:guid}/approval", async (
                Guid id, IAccessControl access, ISegregationOfDuties segregation, CancellationToken ct) =>
            {
                var document = Documents[id];
                var result = await access.AuthorizeValueAsync(
                    DocumentsApprove, new DataScopeRef(DataScopeKind.Branch, document.BranchId),
                    StandardLimits.MaxApprovalAmount, new LimitValue(document.Amount, "COP"), ct);
                result = result.IsSuccess ? await segregation.CheckApprovalAsync(DocumentType, document.CreatedBy, ct) : result;
                return result.IsSuccess ? Results.Ok() : result.Error.ToProblem();
            })
            .RequirePermissionInAnyScope(DocumentsApprove);
        extraEndpoints?.Invoke(endpoints);
    }
}

public sealed record TestingDocument(Guid Id, Guid BranchId, decimal Amount, Guid CreatedBy);

/// <summary>Roles y plan en memoria, por tenant y usuario (sustituto del módulo de plataforma).</summary>
public sealed class InMemoryAccess : IPermissionResolver, IEntitlements
{
    private static readonly string[] Everything = ["platform", "identity", "catalog", TestingModule.PlanFeature];

    private readonly ConcurrentDictionary<(Guid Tenant, Guid User), List<PermissionGrant>> _grants = new();
    private readonly ConcurrentDictionary<(Guid Tenant, string Feature), bool> _features = new();
    private bool _everything;

    public void Grant(Guid tenantId, Guid userId, string permission, DataScopeRef? scope = null) =>
        _grants.GetOrAdd((tenantId, userId), _ => []).Add(new PermissionGrant(permission, scope));

    public void EnableEverything() => _everything = true;

    /// <summary>Contrata un módulo (o una funcionalidad fina: aquí no hace falta distinguirlos).</summary>
    public void EnableFeature(Guid tenantId, string feature) => _features[(tenantId, feature)] = true;

    public Task<IReadOnlyCollection<PermissionGrant>> GetGrantsAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<PermissionGrant>>(
            _grants.TryGetValue((tenantId, userId), out var grants) ? [.. grants] : []);

    public Task<TenantEntitlements> GetAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        string[] codes = _everything ? Everything : [.. _features.Keys.Where(f => f.Tenant == tenantId).Select(f => f.Feature)];
        return Task.FromResult(new TenantEntitlements(codes, codes, IncludedLimits.Nothing));
    }
}

/// <summary>Flags en memoria: todos apagados salvo los que encienda la prueba.</summary>
public sealed class InMemoryFeatureFlags : IFeatureFlags
{
    private readonly ConcurrentDictionary<string, bool> _enabled = new(StringComparer.Ordinal);

    public void Enable(string flag) => _enabled[flag] = true;

    public Task<IReadOnlyCollection<string>> GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<string>>([.. _enabled.Keys]);
}
