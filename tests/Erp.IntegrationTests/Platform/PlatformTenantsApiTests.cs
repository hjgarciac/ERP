using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.Modules.Platform.Contracts.Tenants;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Platform;

/// <summary>El contrato de Platform solo devuelve el tenant del alcance: no hay forma de pedir otro.</summary>
public sealed class PlatformTenantsApiTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Returns_only_the_current_tenant()
    {
        var (mine, _) = (await fixture.CreateTenantAsync(), await fixture.CreateTenantAsync());

        var info = await fixture.AppServices.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            mine, (services, ct) => services.GetRequiredService<IPlatformTenantsApi>().GetCurrentAsync(ct), Ct);

        info.ShouldNotBeNull().Id.ShouldBe(mine);
    }

    [Fact]
    public async Task Without_tenant_in_scope_returns_nothing()
    {
        await using var scope = fixture.AppServices.CreateAsyncScope();

        (await scope.ServiceProvider.GetRequiredService<IPlatformTenantsApi>().GetCurrentAsync(Ct)).ShouldBeNull();
    }
}
