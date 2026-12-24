using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog;
using Erp.Modules.Currencies;
using Erp.Modules.Identity;
using Erp.Modules.Inventory;
using Erp.Modules.Localization;
using Erp.Modules.Localization.Endpoints;
using Erp.Modules.Organization;
using Erp.Modules.Parties;
using Erp.Modules.Platform;
using Erp.Modules.Platform.Infrastructure;
using Erp.Modules.Rules;
using Erp.Modules.Sales;
using Erp.Modules.Rules.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using StackExchange.Redis;
using Testcontainers.RabbitMq;
using Wolverine;

namespace Erp.IntegrationTests.Messaging;

/// <summary>
/// Los dos procesos del ERP contra PostgreSQL, RabbitMQ y Redis reales, con la misma configuración de mensajería que los
/// hosts: <see cref="Publisher"/> como Erp.Api y <see cref="Consumer"/> como Erp.Worker.
/// </summary>
public sealed class MessagingFixture(PostgresFixture postgres, RedisFixture redis) : IAsyncLifetime
{
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:4-alpine").Build();
    private IHost? _publisher;
    private IHost? _consumer;

    public PostgresFixture Postgres => postgres;

    public IHost Publisher => _publisher!;

    public IHost Consumer => _consumer!;

    public EventLog Log => Consumer.Services.GetRequiredService<EventLog>();

    public async ValueTask InitializeAsync()
    {
        await _rabbit.StartAsync();
        // El nodo 1 existió y murió: ningún host de la prueba recibe ese número.
        await PostgresFixture.ExecuteAsync(
            postgres.CatalogOwnerConnectionString, "SELECT nextval('wolverine.wolverine_nodes_node_number_seq')");
        _publisher = await StartAsync(MessagingRole.Publisher);
        _consumer = await StartAsync(MessagingRole.Consumer);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var host in new[] { _publisher, _consumer }.OfType<IHost>())
        {
            await host.StopAsync();
            host.Dispose();
        }

        await _rabbit.DisposeAsync();
    }

    /// <summary>Saca un mensaje de la cola de errores de RabbitMQ; <c>null</c> si está vacía.</summary>
    public async Task<BasicGetResult?> TakeFromErrorQueueAsync(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory { Uri = new Uri(_rabbit.GetConnectionString()) };
        await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        return await channel.BasicGetAsync(ErpMessagingExtensions.ErrorQueue, autoAck: true, cancellationToken);
    }

    private async Task<IHost> StartAsync(MessagingRole role)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = postgres.CatalogAppConnectionString,
            [$"ConnectionStrings:{ErpMessagingExtensions.RabbitMqConnectionStringName}"] = _rabbit.GetConnectionString(),
            // Los mismos pasos que en producción, con esperas cortas.
            ["Messaging:RetryCooldowns:0"] = "00:00:00.050",
            ["Messaging:ScheduledRetries:0"] = "00:00:00.200",
        });
        builder.Services.AddModules(builder.Configuration, [new CatalogModule(), new CurrenciesModule(), new IdentityModule(), new InventoryModule(), new LocalizationModule(), new OrganizationModule(), new PartiesModule(), new PlatformModule(), new RulesModule(), new SalesModule(), new Erp.Modules.Purchasing.PurchasingModule(), new Erp.Localization.CO.ColombiaModule()]);
        builder.Services.AddSingleton(postgres.DataProtection);
        builder.Services.AddSingleton<EventLog>();
        var cache = await redis.GetConnectionStringAsync();
        builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(cache));
        builder.Services.AddWolverine(options =>
        {
            options.UseErpMessaging(builder.Configuration, role);
            options.Discovery.DisableConventionalDiscovery();
            if (role == MessagingRole.Consumer)
            {
                options.Discovery.IncludeType(typeof(OutboxProbeHandler));
                options.Discovery.IncludeType(typeof(UsageEventsHandler));
                options.Discovery.IncludeType(typeof(RulesEventsHandler));
                options.Discovery.IncludeType(typeof(FiscalDocumentHandler));
                options.Discovery.IncludeType(typeof(FiscalConnectionTestHandler));
                options.Durability.ScheduledJobPollingTime = TimeSpan.FromMilliseconds(250);
                options.Durability.NodeReassignmentPollingTime = TimeSpan.FromSeconds(1);
                options.Durability.FirstHealthCheckExecution = TimeSpan.FromSeconds(1);
                options.Durability.HealthCheckPollingTime = TimeSpan.FromSeconds(1);
                options.Durability.CheckAssignmentPeriod = TimeSpan.FromSeconds(1);
                options.Durability.OrphanedMessageSweepPollingTime = TimeSpan.FromSeconds(1);
            }
        });
        var host = builder.Build();
        await host.StartAsync();
        return host;
    }
}

/// <summary>
/// Una sola pareja Api/Worker para todas las pruebas: dos Worker sobre las mismas bases forman un clúster y uno podría
/// reenviar los mensajes del otro a un RabbitMQ distinto.
/// </summary>
[CollectionDefinition(Name)]
#pragma warning disable CA1711 // "Collection" es el término de xUnit.
public sealed class MessagingCollection : ICollectionFixture<MessagingFixture>
#pragma warning restore CA1711
{
    public const string Name = "Messaging";
}
