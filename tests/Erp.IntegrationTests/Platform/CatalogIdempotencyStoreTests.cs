using Erp.BuildingBlocks.Idempotency;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Platform;

public sealed class CatalogIdempotencyStoreTests(PostgresFixture fixture)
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

    private static (string Scope, string Key) NewKey() => ($"-|{Guid.NewGuid()}|POST /api/v1/test", Guid.NewGuid().ToString());

    private Task<IdempotencyBegin> BeginAsync(string scope, string key, string hash) =>
        WithStoreAsync(store => store.BeginAsync(scope, key, hash.PadRight(64, '0'), Ct));

    private async Task<T> WithStoreAsync<T>(Func<IIdempotencyStore, Task<T>> action)
    {
        await using var services = fixture.AppServices.CreateAsyncScope();
        return await action(services.ServiceProvider.GetRequiredService<IIdempotencyStore>());
    }

    private async Task WithStoreAsync(Func<IIdempotencyStore, Task> action)
    {
        await using var services = fixture.AppServices.CreateAsyncScope();
        await action(services.ServiceProvider.GetRequiredService<IIdempotencyStore>());
    }
}
