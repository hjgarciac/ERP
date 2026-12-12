using System.Net;
using System.Net.Http.Json;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Platform;
using Erp.Modules.Platform.Endpoints;

namespace Erp.IntegrationTests.Platform;

/// <summary>Interruptores técnicos: una función apagada no existe para el tenant.</summary>
public sealed class FeatureFlagTests(PostgresFixture fixture, RedisFixture redis) : IAsyncLifetime
{
    private PlatformScenario _scenario = null!;
    private TestUser _admin = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Flag => PurchasingTestModule.Suggestions.Name;

    public async ValueTask InitializeAsync()
    {
        _scenario = await PlatformScenario.StartAsync(fixture, redis);
        _admin = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
    }

    public async ValueTask DisposeAsync()
    {
        // El porcentaje es de toda la plataforma: no debe afectar a otras pruebas.
        await SetPercentageAsync(0);
        await _scenario.DisposeAsync();
    }

    [Fact]
    public async Task A_function_with_its_flag_off_is_hidden_until_it_is_turned_on_for_the_tenant()
    {
        await ShouldBeHiddenAsync(_admin);

        await DecideAsync(true);
        (await GetAsync(_admin)).ShouldBe(HttpStatusCode.OK);
        (await _scenario.MeAsync(_admin)).Flags.ShouldContain(Flag);

        await DecideAsync(false);
        await ShouldBeHiddenAsync(_admin);
    }

    [Fact]
    public async Task The_rollout_percentage_applies_to_everyone_except_tenants_with_their_own_decision()
    {
        var other = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(PostgresFixture.Shard2, plan: "sme"), administrator: true);
        await DecideAsync(false);

        await SetPercentageAsync(100);
        (await GetAsync(other)).ShouldBe(HttpStatusCode.OK);
        await ShouldBeHiddenAsync(_admin);

        await DecideAsync(null);
        (await GetAsync(_admin)).ShouldBe(HttpStatusCode.OK);
        var flag = (await _scenario.Operator.GetFromJsonAsync<TenantFlagListResponse>(
            $"{PlatformConsoleEndpoints.TenantsRoute}/{_admin.TenantId}/flags", Ct))!.Flags.Single(f => f.Name == Flag);
        (flag.Percentage, flag.Decision, flag.Enabled).ShouldBe((100, null, true));

        await SetPercentageAsync(0);
        await ShouldBeHiddenAsync(other);
    }

    [Fact]
    public async Task A_flag_does_not_grant_what_the_plan_does_not_include()
    {
        var entrepreneur = await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(), administrator: true);
        await _scenario.OperateAsync(
            "PUT", $"{PlatformConsoleEndpoints.TenantsRoute}/{entrepreneur.TenantId}/flags/{Flag}", new { enabled = true });

        await AccessTestData.ShouldFailAsync(
            await _scenario.Erp.ClientFor(entrepreneur).GetAsync(PurchasingTestModule.SuggestionsRoute, Ct),
            HttpStatusCode.Forbidden,
            "platform.module_not_licensed");
    }

    [Fact]
    public async Task Unknown_flags_and_percentages_out_of_range_are_rejected()
    {
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(
                _scenario.Operator, "PUT", PlatformConsoleEndpoints.FlagsRoute + "/purchasing.typo", new { percentage = 10 }),
            HttpStatusCode.NotFound,
            "platform.flag.not_found");
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(
                _scenario.Operator, "PUT", $"{PlatformConsoleEndpoints.FlagsRoute}/{Flag}", new { percentage = 101 }),
            HttpStatusCode.BadRequest,
            "platform.flag.percentage_invalid");
        (await _scenario.Operator.GetFromJsonAsync<FeatureFlagListResponse>(PlatformConsoleEndpoints.FlagsRoute, Ct))!
            .Flags.Select(f => f.Name).ShouldBe([PlatformFlags.TenantUsage.Name, Flag]);
    }

    private Task SetPercentageAsync(int percentage) =>
        _scenario.OperateAsync("PUT", $"{PlatformConsoleEndpoints.FlagsRoute}/{Flag}", new { percentage });

    private Task DecideAsync(bool? enabled) =>
        _scenario.OperateAsync("PUT", $"{PlatformConsoleEndpoints.TenantsRoute}/{_admin.TenantId}/flags/{Flag}", new { enabled });

    private async Task<HttpStatusCode> GetAsync(TestUser user)
    {
        using var response = await _scenario.Erp.ClientFor(user).GetAsync(PurchasingTestModule.SuggestionsRoute, Ct);
        return response.StatusCode;
    }

    private async Task ShouldBeHiddenAsync(TestUser user)
    {
        await AccessTestData.ShouldFailAsync(
            await _scenario.Erp.ClientFor(user).GetAsync(PurchasingTestModule.SuggestionsRoute, Ct),
            HttpStatusCode.NotFound,
            "platform.function_unavailable");
        (await _scenario.MeAsync(user)).Flags.ShouldNotContain(Flag);
    }
}
