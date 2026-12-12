namespace Erp.Modules.Platform.Infrastructure.Idempotency;

/// <summary>Petición con <c>Idempotency-Key</c> y su respuesta (cifrada). Caduca a las 24 h.</summary>
internal sealed class IdempotencyRequest
{
    public const int ScopeMaxLength = 400;
    public const int RequestHashLength = 64;

    private IdempotencyRequest()
    {
    }

    public string Scope { get; private set; } = string.Empty;

    public string Key { get; private set; } = string.Empty;

    public string RequestHash { get; private set; } = string.Empty;

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public int? ResponseStatus { get; private set; }

    public string? ResponseContentType { get; private set; }

    /// <summary>Cuerpo de la respuesta cifrado con Data Protection (puede llevar secretos).</summary>
    public string? ResponseBodyProtected { get; private set; }

    public bool IsCompleted => CompletedAt is not null;

    public static IdempotencyRequest Start(string scope, string key, string requestHash, DateTimeOffset now, TimeSpan retention) =>
        new()
        {
            Scope = scope,
            Key = key,
            RequestHash = requestHash,
            StartedAt = now,
            ExpiresAt = now + retention,
        };

    public void Complete(int status, string contentType, string protectedBody, DateTimeOffset now)
    {
        ResponseStatus = status;
        ResponseContentType = contentType;
        ResponseBodyProtected = protectedBody;
        CompletedAt = now;
    }
}
