using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Erp.IntegrationTests.Support;

[assembly: AssemblyFixture(typeof(RedisFixture))]

namespace Erp.IntegrationTests.Support;

/// <summary>Redis real (la misma imagen que el entorno local). Arranca solo si una prueba lo pide.</summary>
public sealed class RedisFixture : IAsyncDisposable
{
    private const int Port = 6379;

    private readonly Lazy<Task<IContainer>> _container = new(StartAsync);

    public async Task<string> GetConnectionStringAsync()
    {
        var container = await _container.Value;
        return $"{container.Hostname}:{container.GetMappedPublicPort(Port)}";
    }

    public async ValueTask DisposeAsync()
    {
        if (_container.IsValueCreated)
        {
            await (await _container.Value).DisposeAsync();
        }
    }

    private static async Task<IContainer> StartAsync()
    {
        var container = new ContainerBuilder("redis:8-alpine")
            .WithPortBinding(Port, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("redis-cli", "ping"))
            .Build();
        await container.StartAsync();
        return container;
    }
}
