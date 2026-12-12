using Microsoft.Extensions.DependencyInjection;
using Weasel.Core.Migrations;
using Wolverine.Persistence.Durability;

namespace Erp.IntegrationTests.Messaging;

/// <summary>
/// Las tablas de mensajería las crea una migración, no Wolverine. Si una versión nueva espera otro esquema, esta prueba
/// falla: agregue una migración con la diferencia.
/// </summary>
[Collection(MessagingCollection.Name)]
public sealed class MessagingStorageTests(MessagingFixture messaging)
{
    [Fact]
    public async Task Migrated_tables_match_what_the_installed_wolverine_version_expects_in_every_database()
    {
        var store = messaging.Consumer.Services.GetRequiredService<IMessageStore>().ShouldBeOfType<MultiTenantedMessageStore>();
        await store.Source.RefreshAsync();
        var shards = store.Source.AllActive();
        shards.Count.ShouldBeGreaterThanOrEqualTo(2);

        foreach (var database in shards.Prepend(store.Main).Cast<IDatabase>())
        {
            await database.AssertDatabaseMatchesConfigurationAsync(TestContext.Current.CancellationToken);
        }
    }
}
