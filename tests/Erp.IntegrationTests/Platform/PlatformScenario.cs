using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Hosting.Authentication;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Platform;

/// <summary>
/// Dos réplicas de la Api que comparten Redis: el operador trabaja en una y el tenant en la otra, así que "al instante"
/// incluye a los demás procesos.
/// </summary>
internal sealed class PlatformScenario : IAsyncDisposable
{
    private PlatformScenario(PostgresFixture fixture, string redis)
    {
        Console = new IdentityApiFactory(fixture, redis: redis, configure: PurchasingTestModule.AddTo);
        Erp = new IdentityApiFactory(fixture, redis: redis, configure: services =>
        {
            PurchasingTestModule.AddTo(services);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(ErpClock);
        });
        Operator = Console.CreateClient();
        Operator.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.CreateToken(
            Guid.CreateVersion7(),
            tenantId: null,
            extraClaims: new Dictionary<string, object>
            {
                ["realm_access"] = new Dictionary<string, object> { ["roles"] = new[] { PlatformPolicies.SuperAdminRole } },
            }));
    }

    public IdentityApiFactory Console { get; }

    public IdentityApiFactory Erp { get; }

    /// <summary>El reloj de la réplica del tenant: el real mientras la prueba no lo detenga.</summary>
    public StoppableClock ErpClock { get; } = new();

    public HttpClient Operator { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<PlatformScenario> StartAsync(PostgresFixture fixture, RedisFixture redis) =>
        new(fixture, await redis.GetConnectionStringAsync());

    public async Task<CurrentIdentity> MeAsync(TestUser user) =>
        (await Erp.ClientFor(user).GetFromJsonAsync<CurrentIdentity>("/api/v1/me", Ct))!;

    public async Task OperateAsync(string method, string route, object? body = null)
    {
        using var response = await AccessTestData.SendAsync(Operator, method, route, body);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }

    public async ValueTask DisposeAsync()
    {
        Operator.Dispose();
        await Console.DisposeAsync();
        await Erp.DisposeAsync();
    }
}

/// <summary>Reloj que la prueba puede detener en un instante: lo que vence no depende de lo que tarde la máquina.</summary>
internal sealed class StoppableClock : TimeProvider
{
    public DateTimeOffset? StoppedAt { get; set; }

    public override DateTimeOffset GetUtcNow() => StoppedAt ?? base.GetUtcNow();
}
