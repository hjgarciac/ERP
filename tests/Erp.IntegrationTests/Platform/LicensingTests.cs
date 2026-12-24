using System.Net;
using System.Net.Http.Json;
using Dapper;
using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Platform.Application.Subscriptions;
using Erp.Modules.Platform.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Platform;

/// <summary>Planes, complementos y excepciones: qué puede usar cada tenant y quién puede cambiarlo.</summary>
public sealed class LicensingTests(PostgresFixture fixture, RedisFixture redis) : IAsyncLifetime
{
    private static readonly string[] ConcurrentPlans = ["sme", "business", "corporate", "sme"];

    private PlatformScenario _scenario = null!;
    private TestUser _admin = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string TenantRoute => $"{PlatformConsoleEndpoints.TenantsRoute}/{_admin.TenantId}";

    public async ValueTask InitializeAsync()
    {
        _scenario = await PlatformScenario.StartAsync(fixture, redis);
        _admin = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true);
    }

    public async ValueTask DisposeAsync() => await _scenario.DisposeAsync();

    [Fact]
    public async Task An_entrepreneur_tenant_cannot_use_purchasing_until_its_plan_changes_and_the_change_is_immediate()
    {
        await ShouldNotBeLicensedAsync();
        (await _scenario.MeAsync(_admin)).Permissions.ShouldNotContain(PurchasingTestModule.OrdersRead);

        await ChangePlanAsync("sme");
        (await GetAsync(PurchasingTestModule.OrdersRoute)).ShouldBe(HttpStatusCode.OK);
        var me = await _scenario.MeAsync(_admin);
        me.Modules.ShouldContain("purchasing");
        me.Permissions.ShouldContain(PurchasingTestModule.OrdersRead);

        await ChangePlanAsync("entrepreneur");
        await ShouldNotBeLicensedAsync();
    }

    [Fact]
    public async Task A_fine_grained_feature_is_required_besides_its_module()
    {
        await ChangePlanAsync("sme");
        await AccessTestData.ShouldFailAsync(
            await _scenario.Erp.ClientFor(_admin).GetAsync(PurchasingTestModule.LotsRoute, Ct),
            HttpStatusCode.Forbidden,
            "auth.plan_feature_disabled");

        await ChangePlanAsync("business");

        (await GetAsync(PurchasingTestModule.LotsRoute)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_exception_grants_a_module_outside_the_plan_until_the_operator_ends_it()
    {
        await _scenario.OperateAsync("POST", TenantRoute + "/exceptions", new
        {
            module = "purchasing", reason = "Prueba de 15 días", validTo = DateTimeOffset.UtcNow.AddDays(15),
        });
        (await GetAsync(PurchasingTestModule.OrdersRoute)).ShouldBe(HttpStatusCode.OK);

        var exception = (await DetailAsync()).Exceptions.ShouldHaveSingleItem();
        exception.Status.ShouldBe("active");
        await _scenario.OperateAsync("DELETE", $"{TenantRoute}/exceptions/{exception.Id}");

        await ShouldNotBeLicensedAsync();
        (await DetailAsync()).Exceptions.ShouldHaveSingleItem().Status.ShouldBe("ended");
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(_scenario.Operator, "DELETE", $"{TenantRoute}/exceptions/{exception.Id}"),
            HttpStatusCode.Conflict,
            "platform.subscription.already_ended");
    }

    [Fact]
    public async Task An_exception_that_expires_stops_granting_without_anyone_doing_anything()
    {
        await ShouldNotBeLicensedAsync();
        var end = DateTimeOffset.UtcNow.AddMinutes(4);
        await _scenario.OperateAsync("POST", TenantRoute + "/exceptions", new
        {
            module = "purchasing", reason = "Corta", validTo = end,
        });

        // Con el reloj detenido, la excepción no vence antes de consultarla por lenta que esté la máquina.
        _scenario.ErpClock.StoppedAt = end.AddSeconds(-2);
        (await GetAsync(PurchasingTestModule.OrdersRoute)).ShouldBe(HttpStatusCode.OK);

        // La caché guarda los derechos un minuto, pero nunca más allá del vencimiento. Redis lleva su propio reloj.
        _scenario.ErpClock.StoppedAt = end;
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);

        await ShouldNotBeLicensedAsync();
    }

    [Fact]
    public async Task Add_ons_multiply_what_they_include_and_may_bring_a_module()
    {
        await _scenario.OperateAsync("POST", TenantRoute + "/add-ons", new { addOn = "documents_1000", quantity = 2 });
        await _scenario.OperateAsync("POST", TenantRoute + "/add-ons", new { addOn = "pos_register", quantity = 1 });
        await _scenario.OperateAsync("POST", TenantRoute + "/add-ons", new
        {
            addOn = "users_5", quantity = 1, validFrom = DateTimeOffset.UtcNow.AddDays(10),
        });

        var detail = await DetailAsync();

        detail.Included.FiscalDocuments.ShouldBe(2300);
        detail.Included.Users.ShouldBe(2, "El de usuarios aún no empieza.");
        detail.Modules.ShouldContain("pos");
        detail.AddOns.Single(a => a.AddOnCode == "users_5").Status.ShouldBe("scheduled");
    }

    [Fact]
    public async Task Plan_history_is_kept_and_choosing_the_current_plan_again_changes_nothing()
    {
        await ChangePlanAsync("business");
        await ChangePlanAsync("business");

        var detail = await DetailAsync();

        detail.PlanCode.ShouldBe("business");
        detail.PlanHistory.Select(p => p.PlanCode).ShouldBe(["business", "entrepreneur"]);
        detail.PlanHistory[0].ValidTo.ShouldBeNull();
        detail.PlanHistory[1].ValidTo.ShouldBe(detail.PlanHistory[0].ValidFrom);
        _scenario.Console.SecurityLog.Events.ShouldContain(e => e.Code == TenantSubscriptions.ChangedEventCode);
    }

    [Fact]
    public async Task Operators_changing_the_plan_at_the_same_time_leave_exactly_one_open_period()
    {
        var responses = await Task.WhenAll(ConcurrentPlans.Select(plan =>
            AccessTestData.SendAsync(_scenario.Operator, "PUT", TenantRoute + "/plan", new { plan })));

        responses.Select(r => r.StatusCode).ShouldAllBe(s => s == HttpStatusCode.NoContent || s == HttpStatusCode.Conflict);
        await using var connection = new NpgsqlConnection(fixture.CatalogOwnerConnectionString);
        (await connection.QueryAsync<bool>(
            """
            SELECT t.plan_id = s.plan_id FROM platform.tenant_subscription s JOIN platform.tenant t ON t.id = s.tenant_id
             WHERE s.tenant_id = @id AND s.valid_to IS NULL
            """,
            new { id = _admin.TenantId })).ShouldBe([true]);
    }

    [Theory]
    [InlineData("plan", "PUT", """{"plan":"gold"}""", "platform.plan.not_found")]
    [InlineData("add-ons", "POST", """{"addOn":"nothing","quantity":1}""", "platform.add_on.not_found")]
    [InlineData("add-ons", "POST", """{"addOn":"users_5","quantity":0}""", "platform.subscription.quantity_invalid")]
    [InlineData("exceptions", "POST", """{"module":"nothing","reason":"x","validTo":"2100-01-01T00:00:00Z"}""", "platform.subscription.product_not_found")]
    [InlineData("exceptions", "POST", """{"module":"pos","feature":"sso","reason":"x","validTo":"2100-01-01T00:00:00Z"}""", "platform.subscription.exception_target_invalid")]
    [InlineData("exceptions", "POST", """{"module":"pos","reason":"x","validTo":"2001-01-01T00:00:00Z"}""", "platform.subscription.period_invalid")]
    public async Task Invalid_changes_are_rejected(string resource, string method, string body, string code) =>
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(
                _scenario.Operator, method, $"{TenantRoute}/{resource}", System.Text.Json.JsonDocument.Parse(body).RootElement),
            HttpStatusCode.BadRequest,
            code);

    [Fact]
    public async Task Changes_in_one_tenant_do_not_affect_another()
    {
        var other = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(PostgresFixture.Shard2), administrator: true);

        await ChangePlanAsync("corporate");

        (await _scenario.MeAsync(other)).Modules.ShouldNotContain("purchasing");
        var detail = (await _scenario.Operator.GetFromJsonAsync<TenantDetailResponse>(
            $"{PlatformConsoleEndpoints.TenantsRoute}/{other.TenantId}", Ct))!;
        detail.PlanHistory.ShouldHaveSingleItem().PlanCode.ShouldBe("entrepreneur");
    }

    [Fact]
    public async Task The_application_role_only_sees_the_contract_of_the_tenant_in_its_session()
    {
        await using var scope = fixture.AppServices.CreateAsyncScope();
        var seen = await scope.ServiceProvider.GetRequiredService<ITenantContracts>()
            .ExecuteAsync(_admin.TenantId, (session, ct) => session.GetContractAsync(ct), Ct);
        seen.Subscriptions.ShouldHaveSingleItem().TenantId.ShouldBe(_admin.TenantId);

        await using var connection = new NpgsqlConnection(fixture.CatalogAppConnectionString);
        (await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM platform.tenant_subscription")).ShouldBe(0);
    }

    [Fact]
    public async Task The_operator_finds_tenants_by_name_page_by_page()
    {
        var marker = Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(fixture.CatalogOwnerConnectionString);
        foreach (var suffix in new[] { "B", "A", "C" })
        {
            await connection.ExecuteAsync(
                "UPDATE platform.tenant SET name = @name WHERE id = @id",
                new { id = await fixture.CreateTenantAsync(), name = $"Empresa_{marker} {suffix}" });
        }

        var first = await ListAsync($"?search=empresa_{marker}&limit=2");
        var second = await ListAsync($"?search=empresa_{marker}&limit=2&cursor={Uri.EscapeDataString(first.NextCursor!)}");

        first.Items.Concat(second.Items).Select(t => t.Name[^1]).ShouldBe(['A', 'B', 'C']);
        second.NextCursor.ShouldBeNull();
        first.Items.ShouldAllBe(t => t.PlanCode == "entrepreneur" && t.Status == "active");
        (await ListAsync($"?search=empresa%25{marker}")).Items.ShouldBeEmpty("El comodín que escribe el usuario es texto.");
    }

    [Theory]
    [InlineData("GET", "plans")]
    [InlineData("GET", "flags")]
    [InlineData("PUT", "flags/platform.tenant_usage")]
    [InlineData("GET", "tenants")]
    [InlineData("GET", "tenants/{id}")]
    [InlineData("GET", "tenants/{id}/usage")]
    [InlineData("GET", "tenants/{id}/flags")]
    [InlineData("PUT", "tenants/{id}/flags/platform.tenant_usage")]
    [InlineData("PUT", "tenants/{id}/plan")]
    [InlineData("POST", "tenants/{id}/add-ons")]
    [InlineData("DELETE", "tenants/{id}/add-ons/{id}")]
    [InlineData("POST", "tenants/{id}/exceptions")]
    [InlineData("DELETE", "tenants/{id}/exceptions/{id}")]
    public async Task A_tenant_administrator_cannot_use_the_platform_console_not_even_for_their_own_tenant(string method, string route)
    {
        var url = $"{PlatformEndpoints.RoutePrefix}/{route.Replace("{id}", _admin.TenantId.ToString(), StringComparison.Ordinal)}";

        using var response = await AccessTestData.SendAsync(
            _scenario.Erp.ClientFor(_admin), method, url, new { plan = "corporate", percentage = 100, enabled = true });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/usage")]
    [InlineData("GET", "/flags")]
    [InlineData("PUT", "/plan")]
    public async Task An_unknown_tenant_returns_404(string method, string resource)
    {
        foreach (var unknown in new[] { Guid.CreateVersion7(), Guid.Empty })
        {
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(
                    _scenario.Operator, method, $"{PlatformConsoleEndpoints.TenantsRoute}/{unknown}{resource}", new { plan = "sme" }),
                HttpStatusCode.NotFound,
                "platform.tenant.not_found");
        }
    }

    [Fact]
    public async Task The_plan_catalog_is_seeded_with_each_plan_including_the_previous_one()
    {
        var catalog = (await _scenario.Operator.GetFromJsonAsync<PlanCatalogResponse>(PlatformConsoleEndpoints.PlansRoute, Ct))!;

        catalog.Plans.Select(p => (p.Code, p.Included.FiscalDocuments, p.Included.Users)).ShouldBe(
            [("entrepreneur", 300, 2), ("sme", 2000, 10), ("business", 10000, 30), ("corporate", null, null)]);
        foreach (var (smaller, larger) in catalog.Plans.Zip(catalog.Plans.Skip(1)))
        {
            smaller.Modules.ShouldBeSubsetOf(larger.Modules);
            smaller.Features.ShouldBeSubsetOf(larger.Features);
        }
    }

    private Task ChangePlanAsync(string plan) => _scenario.OperateAsync("PUT", TenantRoute + "/plan", new { plan });

    private async Task<TenantDetailResponse> DetailAsync() =>
        (await _scenario.Operator.GetFromJsonAsync<TenantDetailResponse>(TenantRoute, Ct))!;

    private async Task<CursorPage<TenantSummaryResponse>> ListAsync(string query) =>
        (await _scenario.Operator.GetFromJsonAsync<CursorPage<TenantSummaryResponse>>(PlatformConsoleEndpoints.TenantsRoute + query, Ct))!;

    private async Task<HttpStatusCode> GetAsync(string route)
    {
        using var response = await _scenario.Erp.ClientFor(_admin).GetAsync(route, Ct);
        return response.StatusCode;
    }

    private async Task ShouldNotBeLicensedAsync() => await AccessTestData.ShouldFailAsync(
        await _scenario.Erp.ClientFor(_admin).GetAsync(PurchasingTestModule.OrdersRoute, Ct),
        HttpStatusCode.Forbidden,
        "platform.module_not_licensed");
}
