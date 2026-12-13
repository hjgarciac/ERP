using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Rules;
using Erp.IntegrationTests.Support;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Messaging;

/// <summary>El evento de publicación llega por el outbox al worker, que hace regir la versión nueva.</summary>
[Collection(MessagingCollection.Name)]
public sealed class RuleSetEventsTests(MessagingFixture messaging)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task If_the_api_dies_right_after_publishing_the_worker_makes_the_new_version_rule()
    {
        var tenant = await messaging.Postgres.CreateTenantAsync(PostgresFixture.Shard2);
        (await LevelAsync(messaging.Publisher.Services)).ShouldBe(RuleEvaluationErrors.NotPublished.Code);

        // Lo mismo que RuleSetPublisher, salvo el último paso: descartar la caché.
        await InTenantAsync(messaging.Publisher.Services, async (services, ct) =>
        {
            var sets = services.GetRequiredService<IRuleSetRepository>();
            var (id, _) = await RuleTestData.SaveDraftAsync(services, level: 1, cancellationToken: ct);
            var draft = (await sets.FindAsync(id, ct))!;
            draft.Publish("Motivo", Guid.NewGuid(), RuleTestData.Definition, [], DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
            services.GetRequiredService<IIntegrationEventPublisher>().Publish(new RuleSetPublished(id, draft.Code, draft.Version));
            await sets.SaveChangesAsync(ct);
            return id;
        });

        var level = string.Empty;
        for (var attempt = 0; attempt < 100 && level != "v1:1"; attempt++)
        {
            await Task.Delay(200, Ct);
            level = await LevelAsync(messaging.Publisher.Services);
        }

        level.ShouldBe("v1:1");
        (await LevelAsync(messaging.Consumer.Services)).ShouldBe("v1:1");

        Task<string> LevelAsync(IServiceProvider process) =>
            InTenantAsync(process, (services, ct) => RuleTestData.LevelAsync(services, null, ct));

        Task<T> InTenantAsync<T>(IServiceProvider process, Func<IServiceProvider, CancellationToken, Task<T>> work) =>
            process.GetRequiredService<TenantScopeFactory>().ExecuteAsync(tenant, work, Ct);
    }
}
