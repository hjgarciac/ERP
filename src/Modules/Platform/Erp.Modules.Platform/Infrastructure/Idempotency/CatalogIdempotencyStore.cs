using System.Text;
using Erp.BuildingBlocks.Idempotency;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Platform.Infrastructure.Idempotency;

/// <summary>
/// Peticiones idempotentes en la base de plataforma. La reserva es atómica (PK <c>(scope, key)</c>); una reserva sin
/// completar más vieja que <see cref="AbandonedAfter"/> se considera abandonada (proceso caído) y se puede retomar.
/// TODO: los endpoints de tenant deberían guardar sus respuestas en su shard (con RLS), no en la base de plataforma.
/// </summary>
internal sealed class CatalogIdempotencyStore(PlatformDbContext db, IDataProtectionProvider dataProtection, TimeProvider clock)
    : IIdempotencyStore
{
    public const string Purpose = "Erp.Platform.Idempotency.Response.v1";
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);
    public static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(5);
    private const int MaxAttempts = 3;

    private readonly IDataProtector _protector = dataProtection.CreateProtector(Purpose);

    public async Task<IdempotencyBegin> BeginAsync(string scope, string key, string requestHash, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var now = clock.GetUtcNow();
            var existing = await db.IdempotencyRequests.SingleOrDefaultAsync(r => r.Scope == scope && r.Key == key, cancellationToken);
            try
            {
                if (existing is null)
                {
                    db.IdempotencyRequests.Add(IdempotencyRequest.Start(scope, key, requestHash, now, Retention));
                    await db.SaveChangesAsync(cancellationToken);
                    return IdempotencyBegin.Started;
                }

                var expired = existing.ExpiresAt <= now;
                var abandoned = !existing.IsCompleted && existing.StartedAt + AbandonedAfter <= now;
                if (!expired && !abandoned)
                {
                    return existing.RequestHash != requestHash ? IdempotencyBegin.KeyReused
                        : existing.IsCompleted ? IdempotencyBegin.Replay(Unprotect(existing))
                        : IdempotencyBegin.InProgress;
                }

                // Caducada o abandonada: se reemplaza (xmin evita que dos peticiones la retomen a la vez).
                db.IdempotencyRequests.Remove(existing);
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (attempt < MaxAttempts && IsRace(ex))
            {
                // Otra petición reservó o retomó la clave a la vez: se vuelve a leer su estado.
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task CompleteAsync(string scope, string key, IdempotentResponse response, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        var request = await db.IdempotencyRequests.SingleAsync(r => r.Scope == scope && r.Key == key, cancellationToken);
        request.Complete(response.StatusCode, response.ContentType, Convert.ToBase64String(_protector.Protect(response.Body)), clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    public async Task ReleaseAsync(string scope, string key, CancellationToken cancellationToken)
    {
        await db.IdempotencyRequests
            .Where(r => r.Scope == scope && r.Key == key && r.CompletedAt == null)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private IdempotentResponse Unprotect(IdempotencyRequest request) =>
        new(request.ResponseStatus!.Value,
            request.ResponseContentType ?? string.Empty,
            _protector.Unprotect(Convert.FromBase64String(request.ResponseBodyProtected ?? string.Empty)));

    private static bool IsRace(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException ||
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
