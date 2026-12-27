using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.IntegrationTests.Tenancy;

/// <summary>Los trabajos periódicos solo visitan los tenants que tienen algo pendiente, y ninguno se queda sin visitar.</summary>
public sealed class PendingTenantsTests(PostgresFixture fixture)
{
    private const string WithProducts = "SELECT 1 FROM catalog.products WHERE tenant_id = $1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_active_tenants_with_work_are_listed()
    {
        var busy = await fixture.CreateTenantAsync();
        var idle = await fixture.CreateTenantAsync();
        var suspended = await fixture.CreateTenantAsync(status: "suspended");
        await fixture.SeedProductAsync(busy);
        await fixture.SeedProductAsync(suspended);

        var pending = await ListAsync(WithProducts);

        pending.ShouldContain(busy);
        pending.ShouldNotContain(idle);
        pending.ShouldNotContain(suspended);
    }

    [Fact]
    public async Task The_question_runs_inside_each_tenant_even_if_it_forgets_to_filter()
    {
        var busy = await fixture.CreateTenantAsync();
        var idle = await fixture.CreateTenantAsync();
        await fixture.SeedProductAsync(busy);

        // Sin filtro por tenant, las políticas de la base siguen dejando ver solo lo suyo.
        var pending = await ListAsync("SELECT 1 FROM catalog.products");

        pending.ShouldContain(busy);
        pending.ShouldNotContain(idle);
    }

    [Fact]
    public async Task Work_for_later_is_listed_when_its_time_comes()
    {
        var tenant = await fixture.CreateTenantAsync();
        await fixture.SeedProductAsync(tenant);
        const string due = "SELECT 1 FROM catalog.products WHERE tenant_id = $1 AND created_at + interval '1 hour' <= $2";

        (await ListAsync(due)).ShouldNotContain(tenant);
        (await ListAsync(due, TimeSpan.FromHours(2))).ShouldContain(tenant);
    }

    [Fact]
    public async Task Every_tenant_gets_its_own_answer_when_they_do_not_fit_in_one_batch()
    {
        var ids = Enumerable.Range(0, PendingTenants<object>.BatchSize * 2 + 5).Select(_ => Guid.CreateVersion7()).ToList();
        var busy = new[] { ids[0], ids[PendingTenants<object>.BatchSize - 1], ids[PendingTenants<object>.BatchSize], ids[^1] };
        foreach (var id in busy)
        {
            await fixture.SeedProductAsync(id);
        }

        (await ListAsync(WithProducts, active: [new ShardTenants(Shard(fixture.AppConnectionString), ids)])).ShouldBe(busy);
    }

    [Fact]
    public async Task A_database_that_does_not_answer_leaves_its_tenants_listed_and_does_not_stop_the_others()
    {
        var unknown = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        var busy = Guid.CreateVersion7();
        await fixture.SeedProductAsync(busy);

        (await ListAsync(WithProducts, active:
        [
            new ShardTenants(Shard(fixture.ForDatabase("erp_no_existe", owner: false)), unknown),
            new ShardTenants(Shard(fixture.AppConnectionString), [Guid.CreateVersion7(), busy]),
        ])).ShouldBe([.. unknown, busy]);
    }

    private static TenantShard Shard(string connectionString) => new("prueba", connectionString, TenantDatabaseKind.Shared);

    private async Task<IReadOnlyList<Guid>> ListAsync(string sql, TimeSpan later = default, IReadOnlyList<ShardTenants>? active = null)
    {
        var scopes = active is null
            ? fixture.AppServices.GetRequiredService<IServiceScopeFactory>()
            : new ServiceCollection().AddSingleton<IActiveTenants>(new FixedTenants(active)).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        return await new PendingTenants<object>(
            sql, scopes, fixture.AppServices.GetRequiredService<ShardConnectionValidator>(), new LaterClock(later),
            NullLogger<PendingTenants<object>>.Instance).ListAsync(Ct);
    }

    private sealed class LaterClock(TimeSpan later) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + later;
    }

    private sealed class FixedTenants(IReadOnlyList<ShardTenants> shards) : IActiveTenants
    {
        public Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ShardTenants>> ListByShardAsync(CancellationToken cancellationToken) => Task.FromResult(shards);
    }
}
