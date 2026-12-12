using Dapper;
using Erp.BuildingBlocks.Idempotency;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Idempotency;

public sealed class IdempotencyStoreTests(PostgresFixture fixture)
{
    private static readonly IdempotentResponse Created = new(201, "application/json", "{\"ok\":true}"u8.ToArray());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Concurrent_request_with_the_same_key_is_in_progress_until_completed_and_then_replayed()
    {
        var (scope, key) = NewKey();

        (await BeginAsync(scope, key, "a")).Status.ShouldBe(IdempotencyBeginStatus.Started);
        (await BeginAsync(scope, key, "a")).Status.ShouldBe(IdempotencyBeginStatus.InProgress);

        await WithStoreAsync(store => store.CompleteAsync(scope, key, Created, Ct));

        var replay = await BeginAsync(scope, key, "a");
        replay.Status.ShouldBe(IdempotencyBeginStatus.Replay);
        replay.Response.ShouldNotBeNull().StatusCode.ShouldBe(201);
        replay.Response.Body.ShouldBe(Created.Body);
        (await BeginAsync(scope, key, "b")).Status.ShouldBe(IdempotencyBeginStatus.KeyReused);
    }

    [Fact]
    public async Task Released_key_can_be_executed_again_but_a_completed_one_is_not_released()
    {
        var (scope, key) = NewKey();
        await BeginAsync(scope, key, "a");

        await WithStoreAsync(store => store.ReleaseAsync(scope, key, Ct));
        (await BeginAsync(scope, key, "a")).Status.ShouldBe(IdempotencyBeginStatus.Started);

        await WithStoreAsync(store => store.CompleteAsync(scope, key, Created, Ct));
        await WithStoreAsync(store => store.ReleaseAsync(scope, key, Ct));
        (await BeginAsync(scope, key, "a")).Status.ShouldBe(IdempotencyBeginStatus.Replay);
    }

    [Fact]
    public async Task Simultaneous_begins_reserve_the_key_only_once()
    {
        var (scope, key) = NewKey();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => BeginAsync(scope, key, "a")));

        results.Count(r => r.Status == IdempotencyBeginStatus.Started).ShouldBe(1);
        results.Count(r => r.Status == IdempotencyBeginStatus.InProgress).ShouldBe(7);
    }

    [Fact]
    public async Task Each_tenant_has_its_own_keys_and_cannot_see_those_of_another()
    {
        var (scope, key) = NewKey();
        var (tenantA, tenantB) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        (await BeginAsync(scope, key, "a", tenantA)).Status.ShouldBe(IdempotencyBeginStatus.Started);
        (await BeginAsync(scope, key, "b", tenantB)).Status.ShouldBe(IdempotencyBeginStatus.Started);

        await using var connection = await fixture.OpenAppConnectionAsync(tenantB);
        var visible = await connection.QueryAsync<Guid>("SELECT tenant_id FROM infra.idempotency_request WHERE key = @key", new { key });
        visible.ShouldBe([tenantB]);
    }

    [Fact]
    public async Task Key_lives_24_hours_and_then_can_be_used_for_another_request()
    {
        var (scope, key) = NewKey();
        var tenant = Guid.CreateVersion7();
        await BeginAsync(scope, key, "a", tenant);
        await using var connection = await fixture.OpenAppConnectionAsync(tenant);
        (await connection.ExecuteScalarAsync<double>(
            "SELECT extract(epoch FROM expires_at - started_at) / 3600 FROM infra.idempotency_request WHERE key = @key", new { key })).ShouldBe(24);

        await connection.ExecuteAsync("UPDATE infra.idempotency_request SET expires_at = now() - interval '1 minute' WHERE key = @key", new { key });

        (await BeginAsync(scope, key, "b", tenant)).Status.ShouldBe(IdempotencyBeginStatus.Started);
    }

    [Fact]
    public async Task Expired_keys_of_the_tenant_are_purged_when_it_uses_a_new_one()
    {
        var (scope, expired) = NewKey();
        var tenant = Guid.CreateVersion7();
        await BeginAsync(scope, expired, "a", tenant);
        await using var connection = await fixture.OpenAppConnectionAsync(tenant);
        await connection.ExecuteAsync("UPDATE infra.idempotency_request SET expires_at = now() - interval '1 minute'");

        var current = Guid.NewGuid().ToString();
        await BeginAsync(scope, current, "a", tenant);

        (await connection.QueryAsync<string>("SELECT key FROM infra.idempotency_request")).ShouldBe([current]);
    }

    [Fact]
    public async Task Request_abandoned_by_a_dead_process_can_be_taken_over_after_five_minutes()
    {
        var (scope, key) = NewKey();
        var tenant = Guid.CreateVersion7();
        await BeginAsync(scope, key, "a", tenant);
        await using var connection = await fixture.OpenAppConnectionAsync(tenant);
        await connection.ExecuteAsync("UPDATE infra.idempotency_request SET started_at = now() - interval '6 minutes'");

        (await BeginAsync(scope, key, "a", tenant)).Status.ShouldBe(IdempotencyBeginStatus.Started);
    }

    private static (string Scope, string Key) NewKey() => ($"-|{Guid.NewGuid()}|POST /api/v1/test", Guid.NewGuid().ToString());

    private Task<IdempotencyBegin> BeginAsync(string scope, string key, string hash, Guid? tenant = null) =>
        WithStoreAsync(store => store.BeginAsync(scope, key, hash.PadRight(64, '0'), Ct), tenant);

    private async Task<T> WithStoreAsync<T>(Func<IIdempotencyStore, Task<T>> action, Guid? tenant)
    {
        await using var services = fixture.CreateScope(tenant);
        return await action(services.ServiceProvider.GetRequiredService<IIdempotencyStore>());
    }

    private async Task WithStoreAsync(Func<IIdempotencyStore, Task> action)
    {
        await using var services = fixture.AppServices.CreateAsyncScope();
        await action(services.ServiceProvider.GetRequiredService<IIdempotencyStore>());
    }
}
