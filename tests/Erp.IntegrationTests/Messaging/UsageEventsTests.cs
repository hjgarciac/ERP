using Dapper;
using Erp.BuildingBlocks.Messaging;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Infrastructure;
using Erp.Modules.Platform.Contracts.Usage;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Messaging;

/// <summary>El uso llega por el outbox de quien lo consume hasta el contador del tenant, en el worker.</summary>
[Collection(MessagingCollection.Name)]
public sealed class UsageEventsTests(MessagingFixture messaging)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Usage_published_with_a_business_change_ends_up_in_the_counter_of_its_tenant()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync(PostgresFixture.Shard2);
        for (var i = 0; i < 3; i++)
        {
            await using var scope = messaging.Postgres.CreateScope(tenant, PostgresFixture.Shard2, messaging.Publisher.Services);
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            db.Products.Add(CatalogTestData.NewProduct());
            scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>()
                .Publish(new UsageRecorded(UsageMetrics.FiscalDocuments, 120, DateTimeOffset.UtcNow, DateOnly.FromDateTime(DateTime.UtcNow)));
            await db.SaveChangesAsync(Ct);
        }

        await using var connection = await messaging.Postgres.OpenAppConnectionAsync(tenant, PostgresFixture.Shard2);
        var counted = 0L;
        for (var attempt = 0; attempt < 100 && counted < 360; attempt++)
        {
            await Task.Delay(200, Ct);
            counted = await connection.ExecuteScalarAsync<long>("SELECT coalesce(sum(value), 0) FROM platform.usage_counter");
        }

        counted.ShouldBe(360);
        (await connection.QueryAsync<long>("SELECT included FROM platform.usage_alert")).ShouldBe([300L]);
    }

    [Fact]
    public async Task If_the_handler_fails_after_counting_the_retry_does_not_count_twice()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync();
        await using var scope = messaging.Postgres.CreateScope(tenant, services: messaging.Publisher.Services);
        var probe = new FailingUsageProbe(Guid.NewGuid(), Failures: 1);

        scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>().Publish(probe);
        await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().SaveChangesAsync(Ct);

        await using var connection = await messaging.Postgres.OpenAppConnectionAsync(tenant);
        for (var attempt = 0; attempt < 100 && messaging.Log.For(probe.Id).Count < 2; attempt++)
        {
            await Task.Delay(100, Ct);
        }

        await Task.Delay(500, Ct);
        messaging.Log.For(probe.Id).Count.ShouldBe(2);
        (await connection.ExecuteScalarAsync<long>("SELECT sum(value) FROM platform.usage_counter")).ShouldBe(10);
    }
}
