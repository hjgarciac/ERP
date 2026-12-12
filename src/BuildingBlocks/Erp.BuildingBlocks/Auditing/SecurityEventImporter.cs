using System.Net;
using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Persistence;

namespace Erp.BuildingBlocks.Auditing;

/// <summary>Evento ocurrido en otro sistema (proveedor de identidad), con su propio id, instante e IP.</summary>
public sealed record ExternalSecurityEvent(Guid Id, DateTimeOffset OccurredAt, IPAddress? IpAddress, SecurityEvent Event);

/// <summary>
/// Copia eventos externos a <c>audit.security_log</c> en el shard del tenant del alcance. Repetir un evento no lo
/// duplica (mismo id e instante). A diferencia de <see cref="ISecurityLog"/>, lanza si no puede guardar: quien importa
/// debe reintentar y no dar el evento por leído.
/// </summary>
public interface ISecurityEventImporter
{
    /// <returns>Cuántos eventos eran nuevos.</returns>
    Task<int> ImportAsync(IReadOnlyCollection<ExternalSecurityEvent> events, CancellationToken cancellationToken);
}

internal sealed class SecurityEventImporter(ScopeConnectionFactory connections) : ISecurityEventImporter
{
    private const string InsertSql = """
        INSERT INTO audit.security_log
            (tenant_id, occurred_at, id, user_id, event_code, outcome, detail, ip_address, correlation_id)
        VALUES
            (@TenantId, @OccurredAt, @Id, @UserId, @Code, @Outcome, @Detail::jsonb, @IpAddress::inet, @CorrelationId)
        ON CONFLICT (tenant_id, occurred_at, id) DO NOTHING
        """;

    public async Task<int> ImportAsync(IReadOnlyCollection<ExternalSecurityEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            return 0;
        }

        var rows = events.Select(e => new
        {
            TenantId = connections.ScopeTenantId,
            e.OccurredAt,
            e.Id,
            e.Event.UserId,
            e.Event.Code,
            Outcome = e.Event.Outcome == SecurityOutcome.Denied ? "denied" : "succeeded",
            Detail = JsonSerializer.Serialize(e.Event.Detail ?? new Dictionary<string, string?>()),
            IpAddress = e.IpAddress?.ToString(),
            CorrelationId = e.Id.ToString("N"),
        });
        await using var scope = await connections.BeginAsync(cancellationToken);
        var inserted = await scope.Connection.ExecuteAsync(
            new CommandDefinition(InsertSql, rows, scope.Transaction, cancellationToken: cancellationToken));
        await scope.CommitAsync(cancellationToken);
        return inserted;
    }
}
