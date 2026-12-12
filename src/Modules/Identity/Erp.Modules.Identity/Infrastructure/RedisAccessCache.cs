using System.Text.Json;
using Erp.Modules.Identity.Application.Access;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Erp.Modules.Identity.Infrastructure;

/// <summary>
/// Claves (una etiqueta <c>{tenant}</c> las mantiene en el mismo nodo de un clúster):
/// <c>erp:access:v1:{tenant}:generation</c> y <c>erp:access:v1:{tenant}:user:{sub}</c>. Se leen juntas en un solo viaje.
/// </summary>
internal sealed partial class RedisAccessCache(IConnectionMultiplexer? redis, ILogger<RedisAccessCache> logger) : IEffectiveAccessCache
{
    /// <summary>Lo máximo que viviría un dato viejo si se perdiera también el evento.</summary>
    private static readonly TimeSpan EntryLifetime = TimeSpan.FromMinutes(10);

    // Mayor que EntryLifetime. Si se pierde, la siguiente es distinta y nada de lo guardado antes vuelve a valer.
    private static readonly TimeSpan GenerationLifetime = TimeSpan.FromDays(1);

    public async Task<CachedAccess> ReadAsync(Guid tenantId, Guid subject)
    {
        // Sin conexión no se espera: las peticiones seguirían, pero cada una tardaría el timeout de Redis.
        if (redis is not { IsConnected: true })
        {
            return CachedAccess.Unavailable;
        }

        try
        {
            var db = redis.GetDatabase();
            var values = await db.StringGetAsync([GenerationKey(tenantId), EntryKey(tenantId, subject)]);
            if (values[0].IsNullOrEmpty)
            {
                await db.StringSetAsync(GenerationKey(tenantId), NewGeneration(), GenerationLifetime, When.NotExists);
                return new CachedAccess(null, await db.StringGetAsync(GenerationKey(tenantId)));
            }

            var entry = values[1].IsNullOrEmpty ? null : JsonSerializer.Deserialize<Entry>((string)values[1]!);
            return new CachedAccess(entry?.Generation == values[0] ? entry.Access : null, values[0]);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or JsonException)
        {
            LogUnavailable(logger, ex);
            return CachedAccess.Unavailable;
        }
    }

    public async Task WriteAsync(Guid tenantId, Guid subject, string generation, EffectiveAccess access)
    {
        if (redis is not { IsConnected: true })
        {
            return;
        }

        try
        {
            await redis.GetDatabase().StringSetAsync(
                EntryKey(tenantId, subject), JsonSerializer.Serialize(new Entry(generation, access)), EntryLifetime);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            LogUnavailable(logger, ex);
        }
    }

    public async Task InvalidateAsync(Guid tenantId)
    {
        if (redis is not null)
        {
            await redis.GetDatabase().StringSetAsync(GenerationKey(tenantId), NewGeneration(), GenerationLifetime);
        }
    }

    public async Task TryInvalidateAsync(Guid tenantId)
    {
        if (redis is not { IsConnected: true })
        {
            return;
        }

        try
        {
            await InvalidateAsync(tenantId);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            LogUnavailable(logger, ex);
        }
    }

    private static string NewGeneration() => Guid.NewGuid().ToString("N");

    private static RedisKey GenerationKey(Guid tenantId) => $"erp:access:v1:{{{tenantId:N}}}:generation";

    private static RedisKey EntryKey(Guid tenantId, Guid subject) => $"erp:access:v1:{{{tenantId:N}}}:user:{subject:N}";

    [LoggerMessage(EventId = 5401, Level = LogLevel.Warning, Message = "La caché de permisos no responde; se usa la base de datos.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);

    private sealed record Entry(string Generation, EffectiveAccess Access);
}
