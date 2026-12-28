using System.Text;
using Dapper;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Messaging;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Messaging;

/// <summary>Outbox transaccional de extremo a extremo: PostgreSQL (shard del tenant) → RabbitMQ → Erp.Worker.</summary>
[Collection(MessagingCollection.Name)]
public sealed class OutboxTests(MessagingFixture messaging)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Event_saved_with_the_business_change_reaches_the_worker_with_its_tenant_shard_and_correlation()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync(PostgresFixture.Shard2);
        await using var scope = messaging.Postgres.CreateScope(tenant, PostgresFixture.Shard2, messaging.Publisher.Services);
        scope.ServiceProvider.GetRequiredService<RequestInfo>().Set("corr-outbox-1", null);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var probe = new OutboxProbe(Guid.NewGuid());

        db.Products.Add(CatalogTestData.NewProduct());
        Publish(scope, probe);
        await db.SaveChangesAsync(Ct);

        await WaitUntilAsync(() => messaging.Log.For(probe.Id).Count > 0);
        messaging.Log.For(probe.Id).ShouldHaveSingleItem().ShouldBe(new EventObservation(tenant, "corr-outbox-1", ProductsVisible: 1));
        db.Database.CurrentTransaction.ShouldBeNull();
        await WaitUntilAsync(async () => await CountOutgoingAsync(probe.Id, PostgresFixture.Shard2) == 0);
    }

    [Fact]
    public async Task The_depth_of_the_queues_and_of_every_outbox_is_measured()
    {
        using var metrics = new RecordedMetrics();
        await using var scope = messaging.Consumer.Services.CreateAsyncScope();

        await ActivatorUtilities.CreateInstance<QueueDepthProbe>(scope.ServiceProvider).CollectAsync(Ct);

        var measured = metrics.Of(QueueDepthProbe.MetricName).Select(m => (m.Tag("queue"), m.Tag("source"))).ToList();
        foreach (var expected in new[]
        {
            ("outbox", "platform"), ("outbox", PostgresFixture.Shard1), ("outbox", PostgresFixture.Shard2),
            (ErpMessagingExtensions.IntegrationEventsQueue, "rabbitmq"), (ErpMessagingExtensions.ErrorQueue, "rabbitmq"),
        })
        {
            measured.ShouldContain(expected);
        }
    }

    [Fact]
    public async Task Events_saved_without_any_other_change_are_published_too()
    {
        // Así reparte el worker un cambio de política: solo publica, sin tocar entidades.
        var tenant = await messaging.Postgres.CreateTenantAsync();
        await using var scope = messaging.Postgres.CreateScope(tenant, services: messaging.Publisher.Services);
        var probe = new OutboxProbe(Guid.NewGuid());

        Publish(scope, probe);
        await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().SaveChangesAsync(Ct);

        await WaitUntilAsync(() => messaging.Log.For(probe.Id).Count > 0);
    }

    [Fact]
    public async Task If_the_transaction_fails_the_event_is_not_published()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync();
        var existing = await messaging.Postgres.SeedProductAsync(tenant);
        await using var scope = messaging.Postgres.CreateScope(tenant, services: messaging.Publisher.Services);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var lost = new OutboxProbe(Guid.NewGuid());

        db.Products.Add(CatalogTestData.NewProduct(existing.Sku));
        Publish(scope, lost);
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));

        db.Database.CurrentTransaction.ShouldBeNull();
        await AssertNeverDeliveredAsync(tenant, lost.Id);
    }

    [Fact]
    public async Task With_an_outer_transaction_the_event_waits_for_the_commit_and_disappears_with_the_rollback()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync();
        await using var scope = messaging.Postgres.CreateScope(tenant, services: messaging.Publisher.Services);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var rolledBack = new OutboxProbe(Guid.NewGuid());
        var committed = new OutboxProbe(Guid.NewGuid());

        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            db.Products.Add(CatalogTestData.NewProduct());
            Publish(scope, rolledBack);
            await db.SaveChangesAsync(Ct);
            await transaction.RollbackAsync(Ct);
        }

        db.ChangeTracker.Clear();
        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            db.Products.Add(CatalogTestData.NewProduct());
            Publish(scope, committed);
            await db.SaveChangesAsync(Ct);
            await AssertNeverDeliveredAsync(tenant, committed.Id);
            await transaction.CommitAsync(Ct);
        }

        await WaitUntilAsync(() => messaging.Log.For(committed.Id).Count > 0);
        await AssertNeverDeliveredAsync(tenant, rolledBack.Id);
    }

    [Fact]
    public async Task Failed_save_inside_an_outer_transaction_drops_only_its_event_and_a_retry_publishes_it_once()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync();
        var existing = await messaging.Postgres.SeedProductAsync(tenant);
        await using var scope = messaging.Postgres.CreateScope(tenant, services: messaging.Publisher.Services);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var probe = new OutboxProbe(Guid.NewGuid());

        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            var duplicate = CatalogTestData.NewProduct(existing.Sku);
            db.Products.Add(duplicate);
            Publish(scope, probe);
            await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));

            db.Entry(duplicate).State = EntityState.Detached;
            db.Products.Add(CatalogTestData.NewProduct());
            await db.SaveChangesAsync(Ct);
            await transaction.CommitAsync(Ct);
        }

        await WaitUntilAsync(() => messaging.Log.For(probe.Id).Count > 0);
        await DeliverSentinelAsync(tenant);
        messaging.Log.For(probe.Id).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Event_left_in_the_outbox_by_a_dead_process_is_sent_by_the_worker()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync();
        await using var scope = messaging.Postgres.CreateScope(tenant, services: messaging.Publisher.Services);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var probe = new OutboxProbe(Guid.NewGuid());
        await db.Database.BeginTransactionAsync(Ct);
        db.Products.Add(CatalogTestData.NewProduct());
        Publish(scope, probe);
        await db.SaveChangesAsync(Ct);

        // Confirmado en la base, pero el proceso "muere" antes de enviar: su nodo (el 1, de MessagingFixture) ya no existe.
        await db.Database.ExecuteSqlRawAsync("UPDATE wolverine.wolverine_outgoing_envelopes SET owner_id = 1; COMMIT", Ct);

        await WaitUntilAsync(() => messaging.Log.For(probe.Id).Count > 0);
    }

    [Fact]
    public async Task Transient_failure_is_retried_with_backoff_and_the_changes_of_failed_attempts_are_rolled_back()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync();
        var probe = new FailingProbe(Guid.NewGuid(), $"SKU-{Guid.NewGuid():N}"[..20], Failures: 2);

        await PublishAsync(tenant, probe);

        // 1 intento + 1 reintento inmediato + 1 programado: los fallidos no dejaron el producto (SKU único).
        await WaitUntilAsync(async () => await CountProductsAsync(tenant, probe.Sku) == 1);
        messaging.Log.For(probe.Id).Count.ShouldBe(3);
        messaging.Log.For(probe.Id).ShouldAllBe(o => o.TenantId == tenant);
    }

    [Fact]
    public async Task Message_that_never_succeeds_ends_in_the_error_queue_and_a_business_rejection_goes_there_without_retries()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync();
        var failing = new FailingProbe(Guid.NewGuid(), $"SKU-{Guid.NewGuid():N}"[..20], Failures: int.MaxValue);
        var rejected = new RejectedProbe(Guid.NewGuid());

        await PublishAsync(tenant, failing);
        await PublishAsync(tenant, rejected);

        var dead = new Dictionary<string, string?>();
        await WaitUntilAsync(async () =>
        {
            while (await messaging.TakeFromErrorQueueAsync(Ct) is { } message)
            {
                dead[Encoding.UTF8.GetString(message.Body.Span)] =
                    message.BasicProperties.Headers?.TryGetValue("tenant-id", out var value) == true && value is byte[] bytes
                        ? Encoding.UTF8.GetString(bytes) : null;
            }

            return TenantOf(failing.Id) is not null && TenantOf(rejected.Id) is not null;
        });
        TenantOf(failing.Id).ShouldBe(tenant.ToString());
        TenantOf(rejected.Id).ShouldBe(tenant.ToString());
        messaging.Log.For(failing.Id).Count.ShouldBe(3);
        messaging.Log.For(rejected.Id).Count.ShouldBe(1);
        (await CountProductsAsync(tenant, failing.Sku)).ShouldBe(0);

        string? TenantOf(Guid id) => dead.FirstOrDefault(m => m.Key.Contains(id.ToString(), StringComparison.Ordinal)).Value;
    }

    private static void Publish(AsyncServiceScope scope, IIntegrationEvent integrationEvent) =>
        scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>().Publish(integrationEvent);

    private async Task PublishAsync(Guid tenant, IIntegrationEvent integrationEvent)
    {
        await using var scope = messaging.Postgres.CreateScope(tenant, services: messaging.Publisher.Services);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        db.Products.Add(CatalogTestData.NewProduct());
        Publish(scope, integrationEvent);
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>No está en el outbox y un evento posterior ya se entregó: el anterior no va a llegar.</summary>
    private async Task AssertNeverDeliveredAsync(Guid tenant, Guid eventId)
    {
        (await CountOutgoingAsync(eventId)).ShouldBe(0);
        await DeliverSentinelAsync(tenant);
        messaging.Log.For(eventId).ShouldBeEmpty();
    }

    private async Task DeliverSentinelAsync(Guid tenant)
    {
        var sentinel = new OutboxProbe(Guid.NewGuid());
        await PublishAsync(tenant, sentinel);
        await WaitUntilAsync(() => messaging.Log.For(sentinel.Id).Count > 0);
    }

    private async Task<long> CountOutgoingAsync(Guid eventId, string shard = PostgresFixture.Shard1)
    {
        await using var connection = await messaging.Postgres.OpenOwnerConnectionAsync(shard);
        return await connection.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM wolverine.wolverine_outgoing_envelopes WHERE position(convert_to(@id, 'UTF8') IN body) > 0",
            new { id = eventId.ToString() });
    }

    private async Task<long> CountProductsAsync(Guid tenant, string sku)
    {
        await using var connection = await messaging.Postgres.OpenOwnerConnectionAsync();
        return await connection.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM catalog.products WHERE tenant_id = @tenant AND sku = @sku", new { tenant, sku });
    }

    private static Task WaitUntilAsync(Func<bool> condition) => WaitUntilAsync(() => Task.FromResult(condition()));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Timeout);
        while (!await condition())
        {
            await Task.Delay(50, timeout.Token);
        }
    }
}
