using System.Collections.Concurrent;
using Dapper;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog;
using Erp.Modules.Currencies;
using Erp.Modules.Identity;
using Erp.Modules.Inventory;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Erp.Modules.Organization;
using Erp.Modules.Parties;
using Erp.Modules.Platform;
using Erp.Modules.Rules;
using Erp.Modules.Sales;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Tracking;

namespace Erp.IntegrationTests.Messaging;

/// <summary>
/// El tenant viaja en el sobre de Wolverine (<c>tenant-id</c>) y el handler se ejecuta con ese tenant (y su shard y
/// RLS); sin tenant válido el mensaje va a la cola de errores sin ejecutarse.
/// </summary>
public sealed class WolverineTenancyTests(PostgresFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly RecordingLoggerProvider _logs = new();
    private IHost? _host;

    private IHost Host => _host!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = fixture.CatalogAppConnectionString,
        });
        builder.Services.AddModules(builder.Configuration, [new CatalogModule(), new CurrenciesModule(), new IdentityModule(), new InventoryModule(), new OrganizationModule(), new PartiesModule(), new PlatformModule(), new RulesModule(), new SalesModule(), new Erp.Modules.Purchasing.PurchasingModule(), new Erp.Localization.CO.ColombiaModule()]);
        builder.Services.AddSingleton(fixture.DataProtection);
        builder.Services.AddSingleton<ProbeLog>();
        builder.Logging.AddProvider(_logs);
        builder.Services.AddWolverine(options =>
        {
            options.UseErpTenancy();
            options.Discovery.DisableConventionalDiscovery().IncludeType(typeof(TenantProbeHandler)).IncludeType(typeof(EfTenantProbeHandler));
        });
        _host = builder.Build();
        await _host.StartAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        _logs.Dispose();
    }

    [Fact]
    public async Task Message_published_in_a_tenant_scope_is_handled_with_that_tenant_and_its_data_only()
    {
        var tenant = await fixture.CreateTenantAsync();
        await fixture.SeedProductAsync(tenant);
        await fixture.SeedProductAsync(tenant);
        await fixture.SeedProductAsync(Guid.CreateVersion7());
        var probe = new TenantProbe(Guid.NewGuid(), Cascade: true);

        var session = await Host.TrackActivity().Timeout(Timeout).IncludeExternalTransports()
            .ExecuteAndWaitAsync((Func<IMessageContext, Task>)(_ => PublishAsTenantAsync(tenant, probe)));

        session.Sent.SingleEnvelope<TenantProbe>().TenantId.ShouldBe(tenant.ToString());
        var log = Host.Services.GetRequiredService<ProbeLog>();
        log.For(probe.Id).ShouldBe([
            new ProbeObservation(nameof(TenantProbe), tenant, ProductsVisible: 2),
            new ProbeObservation(nameof(TenantProbeFollowUp), tenant, ProductsVisible: 2),
        ]);
    }

    [Fact]
    public async Task Handler_using_a_module_DbContext_reads_only_its_tenant_from_its_shard()
    {
        var tenant = await fixture.CreateTenantAsync();
        await fixture.SeedProductAsync(tenant);
        await fixture.SeedProductAsync(Guid.CreateVersion7());
        var probe = new EfTenantProbe(Guid.NewGuid());
        using var metrics = new RecordedMetrics();

        await Host.TrackActivity().Timeout(Timeout)
            .ExecuteAndWaitAsync((Func<IMessageContext, Task>)(_ => Host.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
                tenant,
                (services, _) => services.GetRequiredService<IMessageBus>().PublishAsync(probe).AsTask(),
                Ct)));

        Host.Services.GetRequiredService<ProbeLog>().For(probe.Id)
            .ShouldBe([new ProbeObservation(nameof(EfTenantProbe), tenant, ProductsVisible: 1)]);
        var log = _logs.Logs.Single(l => l.Message == $"prueba {probe.Id}");
        log.Scope[ErpTelemetry.TenantId].ShouldBe(tenant.ToString());
        log.Scope[ErpTelemetry.CorrelationId].ShouldBeOfType<string>().ShouldNotBeEmpty();
        metrics.Of(MessageTelemetryMiddleware.QueueTimeMetric).ShouldContain(m => m.Tag("message_type")!.EndsWith(nameof(EfTenantProbe), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Message_without_tenant_goes_to_the_error_queue_without_running_the_handler()
    {
        var probe = new TenantProbe(Guid.NewGuid(), Cascade: false);

        var session = await Host.TrackActivity().Timeout(Timeout).DoNotAssertOnExceptionsDetected()
            .ExecuteAndWaitAsync((Func<IMessageContext, Task>)(context => context.PublishAsync(probe).AsTask()));

        session.MovedToErrorQueue.SingleEnvelope<TenantProbe>().ShouldNotBeNull();
        Host.Services.GetRequiredService<ProbeLog>().For(probe.Id).ShouldBeEmpty();
    }

    [Fact]
    public async Task Message_for_an_unknown_or_suspended_tenant_goes_to_the_error_queue()
    {
        var suspended = await fixture.CreateTenantAsync(status: "suspended");
        var forUnknown = new TenantProbe(Guid.NewGuid(), Cascade: false);
        var forSuspended = new TenantProbe(Guid.NewGuid(), Cascade: false);

        var session = await Host.TrackActivity().Timeout(Timeout).DoNotAssertOnExceptionsDetected()
            .ExecuteAndWaitAsync((Func<IMessageContext, Task>)(async context =>
            {
                await context.PublishAsync(forUnknown, new DeliveryOptions { TenantId = Guid.CreateVersion7().ToString() });
                await context.PublishAsync(forSuspended, new DeliveryOptions { TenantId = suspended.ToString() });
            }));

        session.MovedToErrorQueue.MessagesOf<TenantProbe>().Count().ShouldBe(2);
        var log = Host.Services.GetRequiredService<ProbeLog>();
        log.For(forUnknown.Id).ShouldBeEmpty();
        log.For(forSuspended.Id).ShouldBeEmpty();
    }

    private Task PublishAsTenantAsync(Guid tenant, TenantProbe probe) =>
        Host.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            tenant,
            (services, _) => services.GetRequiredService<IMessageBus>().PublishAsync(probe).AsTask(),
            Ct);
}

public sealed record TenantProbe(Guid Id, bool Cascade);

public sealed record TenantProbeFollowUp(Guid Id);

public sealed record EfTenantProbe(Guid Id);

public sealed record ProbeObservation(string Message, Guid? TenantId, long ProductsVisible);

public sealed class ProbeLog
{
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<ProbeObservation>> _byProbe = new();

    public void Add(Guid probeId, ProbeObservation observation) =>
        _byProbe.GetOrAdd(probeId, _ => new ConcurrentQueue<ProbeObservation>()).Enqueue(observation);

    public IReadOnlyList<ProbeObservation> For(Guid probeId) =>
        _byProbe.TryGetValue(probeId, out var observations) ? [.. observations] : [];
}

/// <summary>Handler de prueba: registra el tenant que ve y cuántos productos le deja ver RLS en su shard.</summary>
public static class TenantProbeHandler
{
    public static async Task<TenantProbeFollowUp?> Handle(
        TenantProbe probe, ITenantContext tenant, ITenantConnectionFactory connections, ProbeLog log, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(log);
        log.Add(probe.Id, new ProbeObservation(nameof(TenantProbe), tenant?.TenantId, await CountProductsAsync(connections, cancellationToken)));
        return probe.Cascade ? new TenantProbeFollowUp(probe.Id) : null;
    }

    public static async Task Handle(
        TenantProbeFollowUp followUp, ITenantContext tenant, ITenantConnectionFactory connections, ProbeLog log, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(followUp);
        ArgumentNullException.ThrowIfNull(log);
        log.Add(followUp.Id, new ProbeObservation(nameof(TenantProbeFollowUp), tenant?.TenantId, await CountProductsAsync(connections, cancellationToken)));
    }

    private static async Task<long> CountProductsAsync(ITenantConnectionFactory connections, CancellationToken cancellationToken)
    {
        await using var connection = await connections.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition("SELECT count(*) FROM catalog.products", cancellationToken: cancellationToken));
    }
}

/// <summary>Handler de prueba con el DbContext del módulo (filtro EF + RLS sobre el shard del tenant del mensaje).</summary>
public static class EfTenantProbeHandler
{
    public static async Task Handle(
        EfTenantProbe probe, CatalogDbContext db, ITenantContext tenant, ProbeLog log, ILogger<ProbeLog> logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(log);
#pragma warning disable CA1848, CA1873 // Registro de prueba.
        logger.LogWarning("prueba {Id}", probe.Id);
#pragma warning restore CA1848, CA1873
        log.Add(probe.Id, new ProbeObservation(nameof(EfTenantProbe), tenant?.TenantId, await db.Products.LongCountAsync(cancellationToken)));
    }
}
