using System.Net;
using System.Net.Http.Json;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Parties.Application;
using Erp.Modules.Platform;
using Erp.Modules.Platform.Contracts.Parameters;
using Erp.Modules.Platform.Endpoints;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Platform;

/// <summary>Parámetros: herencia entre niveles, historial y quién los cambia.</summary>
public sealed class ParameterTests(PostgresFixture fixture, RedisFixture redis) : IAsyncLifetime
{
    private PlatformScenario _scenario = null!;
    private TestUser _admin = null!;
    private TestStructure _structure = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string MaxLines => PurchasingTestModule.MaxLines.Key;

    private Guid Company => _structure.Company;

    private Guid BranchA => _structure.BranchA;

    private Guid BranchB => _structure.BranchB;

    private HttpClient Admin => _scenario.Console.ClientFor(_admin);

    public async ValueTask InitializeAsync()
    {
        _scenario = await PlatformScenario.StartAsync(fixture, redis);
        _admin = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true, name: "Ana");
        _structure = await OrganizationTestData.CreateStructureAsync(fixture.AppServices, _admin.TenantId);
    }

    public async ValueTask DisposeAsync() => await _scenario.DisposeAsync();

    [Fact]
    public async Task A_branch_value_overrides_the_company_one_which_overrides_the_tenant_one_and_the_default()
    {
        (await ReadAsync(ParameterScope.Branch(Company, BranchA))).ShouldBe(100);

        await SetAsync(MaxLines, "200");
        (await ReadAsync(ParameterScope.Branch(Company, BranchA))).ShouldBe(200);

        await SetAsync(MaxLines, "300", Company);
        (await ReadAsync(ParameterScope.Branch(Company, BranchA))).ShouldBe(300);

        var branch = await SetAsync(MaxLines, "400", Company, BranchA);
        (await ReadAsync(ParameterScope.Branch(Company, BranchA))).ShouldBe(400);
        (await ReadAsync(ParameterScope.Branch(Company, BranchB))).ShouldBe(300);
        (await ReadAsync(ParameterScope.Company(Guid.CreateVersion7()))).ShouldBe(200);
        (await ReadAsync(ParameterScope.Tenant)).ShouldBe(200);

        // Al quitar el de la sucursal vuelve a heredar.
        var inherited = await SetAsync(MaxLines, null, Company, BranchA, branch.ValueId);
        (inherited.Value, inherited.Source, inherited.ValueId).ShouldBe(("300", "company", null));
        (await ReadAsync(ParameterScope.Branch(Company, BranchA))).ShouldBe(300);
    }

    [Fact]
    public async Task The_panel_lists_only_what_can_be_set_at_that_level_with_where_each_value_comes_from()
    {
        await SetAsync(MaxLines, "0250");

        var atBranch = await ListAsync($"?companyId={Company}&branchId={BranchA}");
        atBranch.Select(p => p.Key).ShouldBe([MaxLines, "receivables.cash.session_required", "receivables.cash.tolerance", "sales.bimonetary.reference_currency", "sales.orders.reservation_days", "sales.quotes.validity_days",
            "sales.returns.quarantine_warehouse"]);
        (atBranch[0].Value, atBranch[0].Source, atBranch[0].ValueId).ShouldBe(("250", "tenant", null));
        (await ListAsync()).Select(p => (p.Module, p.Key, p.Source)).ShouldBe(
        [
            ("inventory", "inventory.adjustments.approval_required", null),
            ("inventory", "inventory.costing.scope", null),
            ("inventory", "inventory.movements.max_backdate_days", null),
            ("inventory", "inventory.opening_balances.lock_after_first_document", null),
            ("parties", PartiesParameters.Uniqueness.Key, null),
            ("platform", PlatformParameters.UsageAlertPercentage.Key, null),
            ("purchasing", "purchasing.match.price_tolerance_percent", null),
            ("purchasing", "purchasing.match.quantity_tolerance_percent", null),
            ("purchasing", PurchasingTestModule.ApprovalRequired.Key, null),
            ("purchasing", MaxLines, "tenant"),
            ("receivables", "receivables.balance.indexed", null),
            ("receivables", "receivables.cash.session_required", null),
            ("receivables", "receivables.cash.tolerance", null),
            ("receivables", "receivables.rates.rate_type", null),
            ("sales", "sales.bimonetary.rate_fixing", null),
            ("sales", "sales.bimonetary.reference_currency", null),
            ("sales", "sales.credit.on_exceeded", null),
            ("sales", "sales.kits.price_allocation", null),
            ("sales", "sales.orders.reservation_days", null),
            ("sales", "sales.quotes.validity_days", null),
            ("sales", "sales.returns.quarantine_warehouse", null),
            ("sales", "sales.void.allowed_fiscal_states", null),
        ]);
    }

    [Fact]
    public async Task History_keeps_every_value_with_who_set_it()
    {
        var first = await SetAsync(MaxLines, "10");
        await SetAsync(MaxLines, "20", expected: first.ValueId);

        var history = (await Admin.GetFromJsonAsync<ParameterHistoryResponse>(
            $"{TenantSettingsEndpoints.ParametersRoute}/{MaxLines}/history", Ct))!.Changes;

        history.Select(c => (c.Value, c.SetBy, c.ClosedBy)).ShouldBe([("20", "Ana Prueba", null), ("10", "Ana Prueba", "Ana Prueba")]);
        history[1].ValidTo.ShouldBe(history[0].ValidFrom);
        _scenario.Console.Published.Events.Count(e => e is ParametersChanged).ShouldBe(2);
    }

    [Fact]
    public async Task Whoever_edits_an_outdated_value_gets_a_conflict_instead_of_overwriting()
    {
        await SetAsync(MaxLines, "10");

        await ShouldRejectAsync(MaxLines, new { value = "99" }, HttpStatusCode.Conflict, "concurrency.conflict");
        (await ReadAsync(ParameterScope.Tenant)).ShouldBe(10);
    }

    [Fact]
    public async Task Simultaneous_first_edits_leave_one_current_value()
    {
        var responses = await Task.WhenAll(Enumerable.Range(1, 6).Select(i => AccessTestData.SendAsync(
            Admin, "PUT", $"{TenantSettingsEndpoints.ParametersRoute}/{MaxLines}", new { value = $"{i}" })));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(5);
    }

    [Fact]
    public async Task Invalid_values_levels_and_keys_are_rejected()
    {
        await ShouldRejectAsync(MaxLines, new { value = "0" }, HttpStatusCode.BadRequest, "platform.parameter.value_invalid");
        await ShouldRejectAsync(MaxLines, new { value = "muchas" }, HttpStatusCode.BadRequest, "platform.parameter.value_invalid");
        await ShouldRejectAsync(MaxLines, new { value = "5", branchId = BranchA }, HttpStatusCode.BadRequest, "platform.parameter.scope_invalid");
        await ShouldRejectAsync(
            MaxLines, new { value = "5", companyId = Guid.CreateVersion7(), branchId = BranchA }, HttpStatusCode.BadRequest, "platform.parameter.scope_invalid");
        await ShouldRejectAsync(
            PurchasingTestModule.ApprovalRequired.Key,
            new { value = "true", companyId = Company, branchId = BranchA },
            HttpStatusCode.BadRequest,
            "platform.parameter.level_not_allowed");
        await ShouldRejectAsync("purchasing.orders.typo", new { value = "1" }, HttpStatusCode.NotFound, "platform.parameter.not_found");
    }

    [Fact]
    public async Task Values_of_one_tenant_are_not_seen_by_another_in_the_same_shard()
    {
        var other = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true);
        await SetAsync(MaxLines, "777");

        (await ReadAsync(ParameterScope.Tenant, other.TenantId)).ShouldBe(100);
        var client = _scenario.Erp.ClientFor(other);
        (await client.GetFromJsonAsync<ParameterListResponse>(TenantSettingsEndpoints.ParametersRoute, Ct))!
            .Parameters.ShouldAllBe(p => p.Source == null);
        (await client.GetFromJsonAsync<ParameterHistoryResponse>(
            $"{TenantSettingsEndpoints.ParametersRoute}/{MaxLines}/history", Ct))!.Changes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_the_permission_parameters_can_be_neither_read_nor_changed()
    {
        var member = _scenario.Erp.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        var route = $"{TenantSettingsEndpoints.ParametersRoute}/{MaxLines}";

        foreach (var (method, url) in new[] { ("GET", TenantSettingsEndpoints.ParametersRoute), ("GET", route + "/history"), ("PUT", route) })
        {
            await AccessTestData.ShouldFailAsync(
                await AccessTestData.SendAsync(member, method, url, new { value = "5" }), HttpStatusCode.Forbidden, "auth.permission_denied");
        }
    }

    private async Task<ParameterResponse> SetAsync(
        string key, string? value, Guid? companyId = null, Guid? branchId = null, Guid? expected = null)
    {
        using var response = await AccessTestData.SendAsync(
            Admin, "PUT", $"{TenantSettingsEndpoints.ParametersRoute}/{key}", new { companyId, branchId, value, valueId = expected });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<ParameterResponse>(Ct))!;
    }

    private async Task ShouldRejectAsync(string key, object body, HttpStatusCode status, string code) =>
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(Admin, "PUT", $"{TenantSettingsEndpoints.ParametersRoute}/{key}", body), status, code);

    private async Task<IReadOnlyList<ParameterResponse>> ListAsync(string query = "") =>
        (await Admin.GetFromJsonAsync<ParameterListResponse>(TenantSettingsEndpoints.ParametersRoute + query, Ct))!.Parameters;

    /// <summary>Como lo leería un módulo, en otra réplica que ya tiene la caché llena.</summary>
    private Task<int> ReadAsync(ParameterScope scope, Guid? tenantId = null) =>
        _scenario.Erp.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            tenantId ?? _admin.TenantId,
            (services, ct) => services.GetRequiredService<IParameters>().GetAsync(PurchasingTestModule.MaxLines, scope, ct),
            Ct);
}
