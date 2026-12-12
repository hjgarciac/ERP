namespace Erp.BuildingBlocks.Idempotency;

/// <summary>Respuesta guardada para repetirla ante un reintento con la misma <c>Idempotency-Key</c>.</summary>
public sealed record IdempotentResponse(int StatusCode, string ContentType, byte[] Body);

public enum IdempotencyBeginStatus
{
    /// <summary>Primera vez: la petición queda reservada y debe ejecutarse.</summary>
    Started = 1,

    /// <summary>Ya se completó con la misma petición: se devuelve la respuesta guardada sin ejecutar nada.</summary>
    Replay = 2,

    /// <summary>Otra petición con la misma clave se está ejecutando.</summary>
    InProgress = 3,

    /// <summary>La clave ya se usó con una petición distinta.</summary>
    KeyReused = 4,
}

public sealed record IdempotencyBegin(IdempotencyBeginStatus Status, IdempotentResponse? Response = null)
{
    public static IdempotencyBegin Started { get; } = new(IdempotencyBeginStatus.Started);

    public static IdempotencyBegin InProgress { get; } = new(IdempotencyBeginStatus.InProgress);

    public static IdempotencyBegin KeyReused { get; } = new(IdempotencyBeginStatus.KeyReused);

    public static IdempotencyBegin Replay(IdempotentResponse response) => new(IdempotencyBeginStatus.Replay, response);
}

/// <summary>
/// Almacén de peticiones idempotentes. <paramref name="scope"/> separa las claves por quién llama y a qué endpoint
/// (nunca se comparten entre tenants ni usuarios). Las respuestas pueden llevar datos sensibles: guardarlas cifradas.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>Reserva la clave de forma atómica o informa de su estado.</summary>
    Task<IdempotencyBegin> BeginAsync(string scope, string key, string requestHash, CancellationToken cancellationToken);

    /// <summary>Guarda la respuesta de una petición reservada.</summary>
    Task CompleteAsync(string scope, string key, IdempotentResponse response, CancellationToken cancellationToken);

    /// <summary>Libera la reserva (la ejecución falló sin respuesta): un reintento podrá ejecutarla de nuevo.</summary>
    Task ReleaseAsync(string scope, string key, CancellationToken cancellationToken);
}

/// <summary>Sin almacén registrado, un endpoint idempotente no puede atender peticiones con clave (cerrado por defecto).</summary>
internal sealed class UnconfiguredIdempotencyStore : IIdempotencyStore
{
    public Task<IdempotencyBegin> BeginAsync(string scope, string key, string requestHash, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No hay almacén de idempotencia registrado (IIdempotencyStore).");

    public Task CompleteAsync(string scope, string key, IdempotentResponse response, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No hay almacén de idempotencia registrado (IIdempotencyStore).");

    public Task ReleaseAsync(string scope, string key, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No hay almacén de idempotencia registrado (IIdempotencyStore).");
}
