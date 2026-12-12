using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Microsoft.AspNetCore.DataProtection;

namespace Erp.BuildingBlocks.Idempotency;

/// <summary>
/// Peticiones idempotentes en <c>infra.idempotency_request</c>: en el shard del tenant con RLS o, sin tenant, en la base
/// de plataforma. La reserva es atómica (PK <c>tenant_id, scope, key</c>); una sin completar más vieja que
/// <see cref="AbandonedAfter"/> se considera abandonada (proceso caído) y se puede retomar. Las respuestas se guardan
/// cifradas y caducan a las 24 horas.
/// </summary>
internal sealed class IdempotencyStore(
    ScopeConnectionFactory connections, ICurrentUser currentUser, IDataProtectionProvider dataProtection, TimeProvider clock)
    : IIdempotencyStore
{
    public const string Purpose = "Erp.Idempotency.Response.v1";
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);
    public static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(5);

    private const string ReserveSql = """
        INSERT INTO infra.idempotency_request AS r
            (tenant_id, scope, key, request_hash, started_at, expires_at, created_at, created_by)
        VALUES (@TenantId, @Scope, @Key, @RequestHash, @Now, @ExpiresAt, @Now, @UserId)
        ON CONFLICT (tenant_id, scope, key) DO UPDATE
           SET request_hash = EXCLUDED.request_hash, started_at = EXCLUDED.started_at, expires_at = EXCLUDED.expires_at,
               completed_at = NULL, response_status = NULL, response_content_type = NULL, response_body_protected = NULL,
               updated_at = EXCLUDED.created_at, updated_by = EXCLUDED.created_by
         WHERE r.expires_at <= @Now OR (r.completed_at IS NULL AND r.started_at <= @AbandonedBefore)
        """;

    private const string ReadSql = """
        SELECT request_hash AS RequestHash, completed_at IS NOT NULL AS IsCompleted, response_status AS ResponseStatus,
               response_content_type AS ResponseContentType, response_body_protected AS ResponseBodyProtected
          FROM infra.idempotency_request
         WHERE tenant_id = @TenantId AND scope = @Scope AND key = @Key
        """;

    // Limpieza del TTL al paso: cada tenant borra lo suyo (RLS no deja hacerlo a un trabajo global).
    private const string PurgeSql = """
        DELETE FROM infra.idempotency_request
         WHERE (tenant_id, scope, key) IN (
               SELECT tenant_id, scope, key FROM infra.idempotency_request
                WHERE tenant_id = @TenantId AND expires_at <= @Now
                ORDER BY expires_at LIMIT 100 FOR UPDATE SKIP LOCKED)
        """;

    private const string CompleteSql = """
        UPDATE infra.idempotency_request
           SET completed_at = @Now, response_status = @Status, response_content_type = @ContentType,
               response_body_protected = @Body, updated_at = @Now, updated_by = @UserId
         WHERE tenant_id = @TenantId AND scope = @Scope AND key = @Key AND completed_at IS NULL
        """;

    private const string ReleaseSql = """
        DELETE FROM infra.idempotency_request
         WHERE tenant_id = @TenantId AND scope = @Scope AND key = @Key AND completed_at IS NULL
        """;

    private readonly IDataProtector _protector = dataProtection.CreateProtector(Purpose);

    public async Task<IdempotencyBegin> BeginAsync(string scope, string key, string requestHash, CancellationToken cancellationToken)
    {
        while (true)
        {
            var now = clock.GetUtcNow();
            await using var transaction = await connections.BeginAsync(cancellationToken);
            var arguments = new
            {
                TenantId = connections.ScopeTenantId,
                Scope = scope,
                Key = key,
                RequestHash = requestHash,
                Now = now,
                ExpiresAt = now + Retention,
                AbandonedBefore = now - AbandonedAfter,
                currentUser.UserId,
            };
            if (await ExecuteAsync(transaction, ReserveSql, arguments, cancellationToken) == 1)
            {
                await ExecuteAsync(transaction, PurgeSql, arguments, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return IdempotencyBegin.Started;
            }

            var existing = await transaction.Connection.QuerySingleOrDefaultAsync<StoredRequest>(
                new CommandDefinition(ReadSql, arguments, transaction.Transaction, cancellationToken: cancellationToken));
            if (existing is not null)
            {
                return existing.RequestHash != requestHash ? IdempotencyBegin.KeyReused
                    : existing.IsCompleted ? IdempotencyBegin.Replay(Unprotect(existing))
                    : IdempotencyBegin.InProgress;
            }

            // La liberaron entre la reserva y la lectura: se intenta reservar otra vez.
        }
    }

    public async Task CompleteAsync(string scope, string key, IdempotentResponse response, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        await using var transaction = await connections.BeginAsync(cancellationToken);
        await ExecuteAsync(
            transaction,
            CompleteSql,
            new
            {
                TenantId = connections.ScopeTenantId,
                Scope = scope,
                Key = key,
                Now = clock.GetUtcNow(),
                Status = response.StatusCode,
                response.ContentType,
                Body = _protector.Protect(response.Body),
                currentUser.UserId,
            },
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ReleaseAsync(string scope, string key, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginAsync(cancellationToken);
        await ExecuteAsync(
            transaction, ReleaseSql, new { TenantId = connections.ScopeTenantId, Scope = scope, Key = key }, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static Task<int> ExecuteAsync(TenantTransaction transaction, string sql, object arguments, CancellationToken cancellationToken) =>
        transaction.Connection.ExecuteAsync(
            new CommandDefinition(sql, arguments, transaction.Transaction, cancellationToken: cancellationToken));

    private IdempotentResponse Unprotect(StoredRequest request) =>
        new(request.ResponseStatus!.Value, request.ResponseContentType ?? string.Empty, _protector.Unprotect(request.ResponseBodyProtected!));

    private sealed class StoredRequest
    {
        public string RequestHash { get; init; } = string.Empty;

        public bool IsCompleted { get; init; }

        public int? ResponseStatus { get; init; }

        public string? ResponseContentType { get; init; }

        public byte[]? ResponseBodyProtected { get; init; }
    }
}
