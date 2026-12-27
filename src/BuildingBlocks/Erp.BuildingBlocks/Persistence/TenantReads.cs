using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Erp.BuildingBlocks.Persistence;

public static class TenantReadExtensions
{
    /// <summary>
    /// Ejecuta una lectura. En modo sesión va sin transacción: con <c>READ COMMITTED</c> cada sentencia ve lo confirmado al empezar ella,
    /// con transacción o sin ella, y el <c>COMMIT</c> es un viaje más a la base por cada lectura. Con PgBouncer en modo transacción, o con una
    /// transacción en curso, equivale a <see cref="TenantTransactionExtensions.ExecuteInTenantTransactionAsync{T}"/>, que es la
    /// que hay que usar para escribir o bloquear.
    /// </summary>
    public static async Task<T> ReadInTenantAsync<T>(
        this DbContext db, Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(read);
        if (db.Database.CurrentTransaction is not null || !UsesSessionMode(db))
        {
            return await db.ExecuteInTenantTransactionAsync(read, cancellationToken);
        }

        // Una sola conexión para toda la lectura, aunque sean varias consultas.
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            return await read(cancellationToken);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    // Un DbContext construido a mano no trae los servicios de la aplicación: ante la duda, con transacción.
    private static bool UsesSessionMode(DbContext db) =>
        db.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider?
            .GetService<IOptions<TenantConnectionOptions>>()?.Value.SessionMode == TenantSessionMode.Session;
}

/// <summary>
/// Lo que un repositorio acaba de leer: en una petición varios módulos piden los mismos maestros (la moneda, la empresa, los productos de las
/// líneas) una y otra vez. Vive con el DbContext, así que no sale de la petición ni del tenant; dura unos segundos, para que un trabajo largo
/// vea los cambios de otros; se olvida al guardar, y dentro de una transacción no se usa: allí se lee lo que hay tras el bloqueo.
/// Solo para entidades leídas sin seguimiento, que nadie modifica.
/// </summary>
public sealed class RecentReads<TKey, TValue>
    where TKey : notnull
    where TValue : class
{
    private static readonly TimeSpan Life = TimeSpan.FromSeconds(5);

    private readonly DbContext _db;
    private readonly Dictionary<TKey, TValue?> _found = [];
    private long _since = Stopwatch.GetTimestamp();

    public RecentReads(DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
        db.SavedChanges += (_, _) => _found.Clear();
    }

    public async Task<TValue?> GetAsync(TKey key, Func<CancellationToken, Task<TValue?>> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (_db.Database.CurrentTransaction is not null)
        {
            return await read(cancellationToken);
        }

        ForgetIfOld();
        if (!_found.TryGetValue(key, out var value))
        {
            _found[key] = value = await read(cancellationToken);
        }

        return value;
    }

    /// <summary>Los que existen de <paramref name="keys"/>; <paramref name="read"/> recibe solo los que faltan.</summary>
    public async Task<IReadOnlyList<TValue>> GetManyAsync(
        IReadOnlyCollection<TKey> keys,
        Func<IReadOnlyCollection<TKey>, CancellationToken, Task<IReadOnlyList<TValue>>> read,
        Func<TValue, TKey> keyOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(keyOf);
        if (_db.Database.CurrentTransaction is not null)
        {
            return await read(keys, cancellationToken);
        }

        ForgetIfOld();
        var wanted = keys.Distinct().ToList();
        var missing = wanted.Where(k => !_found.ContainsKey(k)).ToList();
        if (missing.Count > 0)
        {
            var found = (await read(missing, cancellationToken)).ToDictionary(keyOf);
            foreach (var key in missing)
            {
                _found[key] = found.GetValueOrDefault(key);
            }
        }

        return [.. wanted.Select(k => _found[k]).OfType<TValue>()];
    }

    private void ForgetIfOld()
    {
        if (Stopwatch.GetElapsedTime(_since) > Life)
        {
            _found.Clear();
        }

        if (_found.Count == 0)
        {
            _since = Stopwatch.GetTimestamp();
        }
    }
}
