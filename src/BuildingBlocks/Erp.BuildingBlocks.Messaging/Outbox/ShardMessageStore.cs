using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using JasperFx.Descriptors;
using JasperFx.MultiTenancy;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime;

namespace Erp.BuildingBlocks.Messaging.Outbox;

/// <summary>
/// Almacén de mensajes de Wolverine por shard. Wolverine abre por su cuenta un almacén (con su pool de conexiones y sus
/// agentes) por cada tenant; con miles de tenants en pocos shards sería inviable. Aquí sus "tenants" son los shards y
/// <see cref="ShardMessageSource"/> traduce tenant → shard con el catálogo.
/// </summary>
internal static class ShardMessageStore
{
    /// <summary>Envuelve el <see cref="IMessageStore"/> que registró <c>PersistMessagesWithPostgresql</c>.</summary>
    public static void Replace(IServiceCollection services, ShardConnectionStrings shards)
    {
        var original = services.Last(d => d.ServiceType == typeof(IMessageStore));
        services.Remove(original);
        services.AddSingleton<IMessageStore>(provider =>
        {
            shards.Scopes = provider.GetRequiredService<IServiceScopeFactory>();
            var store = (MultiTenantedMessageStore)original.ImplementationFactory!(provider);
            return new MultiTenantedMessageStore(
                store.Main,
                provider.GetRequiredService<IWolverineRuntime>(),
                new ShardMessageSource(store.Source, store.Main, shards.Scopes));
        });
    }
}

/// <summary>Shards del catálogo como los "tenants" del proveedor PostgreSQL de Wolverine (clave del shard → conexión).</summary>
internal sealed class ShardConnectionStrings : ITenantedSource<string>
{
    private volatile IReadOnlyList<Assignment<string>> _shards = [];

    public IServiceScopeFactory Scopes { get; set; } = null!;

    public DatabaseCardinality Cardinality => DatabaseCardinality.DynamicMultiple;

    public async ValueTask<string> FindAsync(string tenantId)
    {
        if (Find(tenantId) is null)
        {
            await RefreshAsync(); // Shard registrado después de arrancar.
        }

        return Find(tenantId) ?? throw new InvalidOperationException($"El shard '{tenantId}' no está registrado en el catálogo.");
    }

    public async Task RefreshAsync()
    {
        await using var scope = Scopes.CreateAsyncScope();
        var validator = scope.ServiceProvider.GetRequiredService<ShardConnectionValidator>();
        var shards = await scope.ServiceProvider.GetRequiredService<ITenantDatabaseDirectory>().ListAsync(CancellationToken.None);
        _shards = [.. shards.Select(s => new Assignment<string>(s.ShardKey, validator.Validate(s.ConnectionString)))];
    }

    public IReadOnlyList<string> AllActive() => [.. _shards.Select(s => s.Value)];

    public IReadOnlyList<Assignment<string>> AllActiveByTenant() => _shards;

    private string? Find(string shardKey) => _shards.FirstOrDefault(s => s.TenantId == shardKey)?.Value;
}

/// <summary>
/// Resuelve el almacén de un mensaje por su tenant. Un mensaje sin tenant utilizable se guarda en la base de
/// plataforma: ahí el middleware de tenant lo rechaza y termina en la cola de errores en lugar de perderse.
/// </summary>
internal sealed class ShardMessageSource(ITenantedMessageSource shards, IMessageStore platform, IServiceScopeFactory scopes)
    : ITenantedMessageSource
{
    public DatabaseCardinality Cardinality => shards.Cardinality;

    public async ValueTask<IMessageStore> FindAsync(string tenantId)
    {
        if (!Guid.TryParse(tenantId, out var id) || id == Guid.Empty)
        {
            return platform;
        }

        await using var scope = scopes.CreateAsyncScope();
        var resolution = await scope.ServiceProvider.GetRequiredService<ITenantShardResolver>().ResolveAsync(id, CancellationToken.None);
        return resolution is { Status: TenantResolutionStatus.Active, Shard: { } shard }
            ? await shards.FindAsync(shard.ShardKey)
            : platform;
    }

    public Task RefreshAsync() => shards.RefreshAsync();

    public Task RefreshLiteAsync() => shards.RefreshLiteAsync();

    public IReadOnlyList<IMessageStore> AllActive() => shards.AllActive();

    public IReadOnlyList<Assignment<IMessageStore>> AllActiveByTenant() => shards.AllActiveByTenant();
}
