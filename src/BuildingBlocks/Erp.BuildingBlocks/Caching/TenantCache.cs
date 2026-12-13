using System.Text.Json;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Erp.BuildingBlocks.Caching;

/// <summary>Respuesta de <see cref="ITenantCache"/>.</summary>
/// <param name="Value">Lo guardado, o <c>null</c> si hay que calcularlo.</param>
/// <param name="Generation">Para guardar lo que se calcule; <c>null</c> si la caché no está disponible.</param>
public sealed record CachedValue<T>(T? Value, string? Generation)
    where T : class;

/// <summary>
/// Caché de datos calculados de un tenant, compartida por todos los procesos. Cada área de cada tenant tiene una
/// generación, que se lee ANTES de ir a la base; al cambiar los datos el área estrena generación, así que un cálculo que
/// empezó antes del cambio se descarta aunque se guarde después.
/// </summary>
public interface ITenantCache
{
    /// <summary>Nunca falla: sin caché se lee de la base.</summary>
    /// <param name="dependencies">Áreas de las que también sale el dato: cambiar cualquiera de ellas lo descarta.</param>
    Task<CachedValue<T>> ReadAsync<T>(Guid tenantId, string area, string key, params CacheDependency[] dependencies)
        where T : class;

    /// <summary>Guarda lo calculado, salvo que el área haya cambiado desde que se leyó.</summary>
    /// <param name="generation">La que devolvió <see cref="ReadAsync{T}"/>.</param>
    /// <param name="lifetime">Lo máximo que viviría un dato viejo si se perdiera la invalidación.</param>
    Task WriteAsync<T>(Guid tenantId, string area, string key, string generation, T value, TimeSpan lifetime)
        where T : class;

    /// <summary>Descarta toda el área del tenant. Falla si no hay conexión: un mensaje debe reintentarse.</summary>
    Task InvalidateAsync(Guid tenantId, string area);

    /// <summary>Como <see cref="InvalidateAsync"/>, sin fallar si la caché no responde.</summary>
    Task TryInvalidateAsync(Guid tenantId, string area);
}

public static class TenantCacheExtensions
{
    /// <summary>Lo guardado o, si falta, lo que calcule <paramref name="load"/>.</summary>
    public static async Task<T> GetOrLoadAsync<T>(
        this ITenantCache cache,
        Guid tenantId,
        string area,
        string key,
        TimeSpan lifetime,
        Func<Task<T>> load,
        params CacheDependency[] dependencies)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(load);
        var cached = await cache.ReadAsync<T>(tenantId, area, key, dependencies);
        if (cached.Value is { } known)
        {
            return known;
        }

        var value = await load();
        if (cached.Generation is { } generation)
        {
            await cache.WriteAsync(tenantId, area, key, generation, value, lifetime);
        }

        return value;
    }
}

/// <summary>
/// Claves: <c>erp:{área}:v1:{tenant}:generation</c> y <c>erp:{área}:v1:{tenant}:data:{clave}</c>. Se piden a la vez pero por
/// separado: las de otro tenant pueden estar en otro nodo de un clúster.
/// </summary>
/// <param name="redis"><c>null</c> en procesos sin Redis (herramientas): se lee siempre de la base.</param>
/// <param name="logger">Avisa cuando la caché no responde.</param>
public sealed partial class RedisTenantCache(IConnectionMultiplexer? redis, ILogger<RedisTenantCache> logger) : ITenantCache
{
    // Mayor que la vida de cualquier dato. Si se pierde, la siguiente es distinta y nada de lo guardado antes vuelve a valer.
    private static readonly TimeSpan GenerationLifetime = TimeSpan.FromDays(1);

    public async Task<CachedValue<T>> ReadAsync<T>(Guid tenantId, string area, string key, params CacheDependency[] dependencies)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(dependencies);

        // Sin conexión no se espera: las peticiones seguirían, pero cada una tardaría el timeout de Redis.
        if (redis is not { IsConnected: true })
        {
            return new CachedValue<T>(null, null);
        }

        try
        {
            var db = redis.GetDatabase();
            var reading = db.StringGetAsync(Key(tenantId, area, "data:" + key));
            var generations = await Task.WhenAll(
                dependencies.Prepend(new CacheDependency(tenantId, area)).Select(d => GetGenerationAsync(db, d)));
            var saved = await reading;
            if (generations.Any(g => g is null))
            {
                return new CachedValue<T>(null, null);
            }

            var generation = string.Join('.', generations);
            var entry = saved.IsNullOrEmpty ? null : JsonSerializer.Deserialize<Entry<T>>((string)saved!);
            return new CachedValue<T>(entry?.Generation == generation ? entry.Value : null, generation);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or JsonException)
        {
            LogUnavailable(logger, ex, area);
            return new CachedValue<T>(null, null);
        }
    }

    public async Task WriteAsync<T>(Guid tenantId, string area, string key, string generation, T value, TimeSpan lifetime)
        where T : class
    {
        if (redis is not { IsConnected: true } || lifetime <= TimeSpan.Zero)
        {
            return;
        }

        try
        {
            await redis.GetDatabase().StringSetAsync(
                Key(tenantId, area, "data:" + key), JsonSerializer.Serialize(new Entry<T>(generation, value)), lifetime);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            LogUnavailable(logger, ex, area);
        }
    }

    public async Task InvalidateAsync(Guid tenantId, string area)
    {
        if (redis is not null)
        {
            await redis.GetDatabase().StringSetAsync(Key(tenantId, area, "generation"), NewGeneration(), GenerationLifetime);
        }
    }

    public async Task TryInvalidateAsync(Guid tenantId, string area)
    {
        if (redis is not { IsConnected: true })
        {
            return;
        }

        try
        {
            await InvalidateAsync(tenantId, area);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            LogUnavailable(logger, ex, area);
        }
    }

    private static async Task<string?> GetGenerationAsync(IDatabase db, CacheDependency dependency)
    {
        var key = Key(dependency.TenantId, dependency.Area, "generation");
        var generation = await db.StringGetAsync(key);
        if (generation.IsNullOrEmpty)
        {
            await db.StringSetAsync(key, NewGeneration(), GenerationLifetime, When.NotExists);
            generation = await db.StringGetAsync(key);
        }

        return generation;
    }

    private static string NewGeneration() => Guid.NewGuid().ToString("N");

    private static RedisKey Key(Guid tenantId, string area, string key) => $"erp:{area}:v1:{{{tenantId:N}}}:{key}";

    [LoggerMessage(EventId = 2401, Level = LogLevel.Warning, Message = "La caché de {Area} no responde; se usa la base de datos.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception, string area);

    private sealed record Entry<T>(string Generation, T Value);
}
