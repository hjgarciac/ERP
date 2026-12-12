using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Hosting.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Api;

public sealed class ApiPermissionTests(PermissionApiFactory factory) : IClassFixture<PermissionApiFactory>
{
    private const string PermissionDenied = "auth.permission_denied";
    private const string ModuleNotLicensed = "platform.module_not_licensed";
    private const string ScopeDenied = "auth.scope_denied";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task User_without_the_permission_gets_403_permission_denied()
    {
        var (tenant, user) = NewTenantWithPlan();

        using var response = await GetAsync(TestingModule.WidgetsRoute, tenant, user);

        await ShouldBeForbiddenAsync(response, PermissionDenied);
    }

    [Fact]
    public async Task User_with_tenant_wide_grant_is_allowed()
    {
        var (tenant, user) = NewTenantWithPlan();
        factory.Access.Grant(tenant, user, TestingModule.WidgetsRead);

        using var response = await GetAsync(TestingModule.WidgetsRoute, tenant, user);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Grant_of_another_permission_does_not_allow()
    {
        var (tenant, user) = NewTenantWithPlan();
        factory.Access.Grant(tenant, user, TestingModule.StockRead);

        using var response = await GetAsync(TestingModule.WidgetsRoute, tenant, user);

        await ShouldBeForbiddenAsync(response, PermissionDenied);
    }

    [Fact]
    public async Task Tenant_without_the_module_in_its_plan_gets_403_even_with_the_permission()
    {
        var tenant = Guid.CreateVersion7();
        var user = Guid.CreateVersion7();
        factory.Access.Grant(tenant, user, TestingModule.WidgetsRead);

        using var response = await GetAsync(TestingModule.WidgetsRoute, tenant, user);

        await ShouldBeForbiddenAsync(response, ModuleNotLicensed);
    }

    [Fact]
    public async Task Grant_in_one_tenant_does_not_apply_when_the_token_is_for_another_tenant()
    {
        var (tenantA, user) = NewTenantWithPlan();
        var (tenantB, _) = NewTenantWithPlan();
        factory.Access.Grant(tenantA, user, TestingModule.WidgetsRead);

        using var response = await GetAsync(TestingModule.WidgetsRoute, tenantB, user);

        await ShouldBeForbiddenAsync(response, PermissionDenied);
    }

    [Fact]
    public async Task Grant_limited_to_a_warehouse_allows_only_that_warehouse()
    {
        var (tenant, user) = NewTenantWithPlan();
        var allowed = Guid.CreateVersion7();
        factory.Access.Grant(tenant, user, TestingModule.StockRead, new DataScopeRef(DataScopeKind.Warehouse, allowed));

        using var ok = await GetAsync(TestingModule.StockRoute(allowed), tenant, user);
        using var other = await GetAsync(TestingModule.StockRoute(Guid.CreateVersion7()), tenant, user);

        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldBeForbiddenAsync(other, ScopeDenied);
    }

    [Fact]
    public async Task Grant_scoped_to_a_branch_with_the_same_id_does_not_cover_a_warehouse()
    {
        var (tenant, user) = NewTenantWithPlan();
        var id = Guid.CreateVersion7();
        factory.Access.Grant(tenant, user, TestingModule.StockRead, new DataScopeRef(DataScopeKind.Branch, id));

        using var response = await GetAsync(TestingModule.StockRoute(id), tenant, user);

        await ShouldBeForbiddenAsync(response, ScopeDenied);
    }

    [Fact]
    public async Task Scoped_grant_does_not_open_endpoints_that_return_the_whole_tenant()
    {
        var (tenant, user) = NewTenantWithPlan();
        factory.Access.Grant(tenant, user, TestingModule.WidgetsRead, new DataScopeRef(DataScopeKind.Warehouse, Guid.CreateVersion7()));

        using var response = await GetAsync(TestingModule.WidgetsRoute, tenant, user);

        await ShouldBeForbiddenAsync(response, ScopeDenied);
    }

    [Fact]
    public async Task Tenant_wide_grant_covers_any_warehouse()
    {
        var (tenant, user) = NewTenantWithPlan();
        factory.Access.Grant(tenant, user, TestingModule.StockRead);

        using var response = await GetAsync(TestingModule.StockRoute(Guid.CreateVersion7()), tenant, user);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Request_without_token_to_a_permission_endpoint_returns_401()
    {
        using var response = await factory.CreateClient().GetAsync(TestingModule.WidgetsRoute, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Default_access_without_platform_module_denies_everything()
    {
        await using var api = new ApiFactory();
        using var scope = api.Services.CreateScope();

        var grants = await scope.ServiceProvider.GetRequiredService<IPermissionResolver>()
            .GetGrantsAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), Ct);
        var entitlements = await scope.ServiceProvider.GetRequiredService<IEntitlements>().GetAsync(Guid.CreateVersion7(), Ct);

        grants.ShouldBeEmpty();
        entitlements.HasModule("catalog").ShouldBeFalse();
    }

    [Fact]
    public void Api_does_not_start_with_an_api_endpoint_without_permission()
    {
        using var api = new MisconfiguredApiFactory(e => e.MapGet("/api/v1/testing/open", () => "abierto"));

        var error = Should.Throw<InvalidOperationException>(() => api.CreateClient());

        error.Message.ShouldContain("no exige permiso");
    }

    [Fact]
    public void Api_does_not_start_with_an_anonymous_api_endpoint_without_explicit_exemption()
    {
        using var api = new MisconfiguredApiFactory(e => e.MapGet("/api/v1/testing/public", () => "público").AllowAnonymous());

        Should.Throw<InvalidOperationException>(() => api.CreateClient()).Message.ShouldContain("no exige permiso");
    }

    [Fact]
    public void Api_does_not_start_with_a_write_endpoint_that_does_not_accept_idempotency_key()
    {
        using var api = new MisconfiguredApiFactory(e =>
            e.MapPost("/api/v1/testing/widgets", () => "x").RequirePermission(TestingModule.WidgetsRead));

        Should.Throw<InvalidOperationException>(() => api.CreateClient()).Message.ShouldContain("Idempotency-Key");
    }

    [Fact]
    public void Api_does_not_start_with_an_undeclared_permission()
    {
        using var api = new MisconfiguredApiFactory(e =>
            e.MapGet("/api/v1/testing/ghost", () => "x").RequirePermission("testing.ghosts.read"));

        Should.Throw<InvalidOperationException>(() => api.CreateClient()).Message.ShouldContain("ningún módulo declaró");
    }

    [Fact]
    public void Api_does_not_start_when_the_scope_parameter_is_not_in_the_route()
    {
        using var api = new MisconfiguredApiFactory(e =>
            e.MapGet("/api/v1/testing/stock", () => "x").RequirePermission(TestingModule.StockRead, DataScopeKind.Warehouse, "warehouseId"));

        Should.Throw<InvalidOperationException>(() => api.CreateClient()).Message.ShouldContain("warehouseId");
    }

    [Fact]
    public void Permission_names_must_follow_module_resource_action()
    {
        Should.Throw<ArgumentException>(() => new PermissionDefinition("catalog.products", "k", "f"));
        Should.Throw<ArgumentException>(() => new PermissionDefinition("Catalog.Products.Read", "k", "f"));
        Should.Throw<ArgumentException>(() => new RequirePermissionAttribute("catalog products read"));
        new PermissionDefinition("catalog.price_lists.read", "k", "f").Module.ShouldBe("catalog");
    }

    [Fact]
    public void A_module_cannot_declare_permissions_of_another_module()
    {
        var services = new ServiceCollection();

        Should.Throw<InvalidOperationException>(() => services.AddPermissions("sales",
            new PermissionDefinition("catalog.products.read", "k", "f")));
    }

    private (Guid Tenant, Guid User) NewTenantWithPlan()
    {
        var tenant = Guid.CreateVersion7();
        factory.Access.EnableFeature(tenant, TestingModule.PlanFeature);
        return (tenant, Guid.CreateVersion7());
    }

    private async Task<HttpResponseMessage> GetAsync(string route, Guid tenant, Guid user)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.CreateToken(user, tenant));
        return await factory.CreateClient().SendAsync(request, Ct);
    }

    private static async Task ShouldBeForbiddenAsync(HttpResponseMessage response, string code)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(Ct), cancellationToken: Ct);
        body.RootElement.GetProperty("code").GetString().ShouldBe(code);
    }
}
