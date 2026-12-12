using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Persistence;
using Microsoft.Extensions.Logging;

namespace Erp.BuildingBlocks.Auditing;

/// <summary>Resultado de un evento de seguridad.</summary>
public enum SecurityOutcome
{
    Succeeded = 1,
    Denied = 2,
}

/// <summary>
/// Evento sensible: acceso denegado, cambio de permisos, exportación de datos, acción de un operador de plataforma...
/// <paramref name="Code"/> es estable (<c>access.permission_denied</c>). <paramref name="Detail"/> no debe llevar secretos.
/// </summary>
public sealed record SecurityEvent(
    string Code, SecurityOutcome Outcome, Guid? UserId, IReadOnlyDictionary<string, string?>? Detail = null);

/// <summary>Códigos de los eventos que registra el propio kernel.</summary>
public static class SecurityEventCodes
{
    public const string PermissionDenied = "access.permission_denied";
    public const string TenantRejected = "access.tenant_rejected";
    public const string UserRejected = "access.user_rejected";
}

/// <summary>
/// Bitácora de seguridad (<c>audit.security_log</c>), aparte de la auditoría de datos. Se escribe en su propia
/// transacción: un intento denegado queda registrado aunque la operación se revierta o no exista.
/// </summary>
public interface ISecurityLog
{
    /// <summary>
    /// Registra el evento en el shard del tenant actual o, sin tenant, en la base de plataforma. Si la base falla, lo
    /// deja en el log del proceso como error y no lanza: la respuesta al usuario no depende de la bitácora.
    /// No recibe un <see cref="CancellationToken"/> a propósito: quien corta la conexión no puede evitar que su intento
    /// denegado, o un cambio ya confirmado, quede registrado.
    /// </summary>
    Task WriteAsync(SecurityEvent securityEvent);
}

internal sealed partial class SecurityLog(
    ScopeConnectionFactory connections, IRequestInfo request, TimeProvider clock, ILogger<SecurityLog> logger)
    : ISecurityLog
{
    /// <summary>Tope propio, ya que no depende de la petición.</summary>
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(5);

    private const string InsertSql = """
        INSERT INTO audit.security_log
            (tenant_id, occurred_at, id, user_id, event_code, outcome, detail, ip_address, correlation_id)
        VALUES
            (@TenantId, @OccurredAt, @Id, @UserId, @Code, @Outcome, @Detail::jsonb, @IpAddress::inet, @CorrelationId)
        """;

    public async Task WriteAsync(SecurityEvent securityEvent)
    {
        ArgumentNullException.ThrowIfNull(securityEvent);
        var now = clock.GetUtcNow();
        using var timeout = new CancellationTokenSource(WriteTimeout);
        try
        {
            await using var scope = await connections.BeginAsync(timeout.Token);
            await scope.Connection.ExecuteAsync(new CommandDefinition(
                InsertSql,
                new
                {
                    TenantId = connections.ScopeTenantId,
                    OccurredAt = now,
                    Id = Guid.CreateVersion7(now),
                    securityEvent.UserId,
                    securityEvent.Code,
                    Outcome = securityEvent.Outcome == SecurityOutcome.Denied ? "denied" : "succeeded",
                    Detail = JsonSerializer.Serialize(securityEvent.Detail ?? new Dictionary<string, string?>()),
                    IpAddress = request.IpAddress?.ToString(),
                    request.CorrelationId,
                },
                scope.Transaction,
                cancellationToken: timeout.Token));
            await scope.CommitAsync(timeout.Token);
        }
#pragma warning disable CA1031 // La respuesta al usuario no depende de la bitácora.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogNotStored(logger, ex, securityEvent.Code, securityEvent.Outcome, securityEvent.UserId, request.CorrelationId);
        }
    }

    [LoggerMessage(EventId = 2301, Level = LogLevel.Error,
        Message = "No se pudo guardar el evento de seguridad {Code} ({Outcome}) del usuario {UserId}, correlación {CorrelationId}.")]
    private static partial void LogNotStored(
        ILogger logger, Exception exception, string code, SecurityOutcome outcome, Guid? userId, string correlationId);
}
