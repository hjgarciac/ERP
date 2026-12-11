using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using OpenTelemetry;

namespace Erp.BuildingBlocks.Hosting.Health;

/// <summary>
/// Abre una conexión y verifica que el rol NO sea superusuario ni tenga BYPASSRLS: con un rol así las políticas
/// RLS no aplican y se perdería la segunda defensa del aislamiento entre tenants.
/// </summary>
internal sealed class PostgresHealthCheck(string connectionString) : IHealthCheck
{
    private const string Sql =
        "SELECT current_database(), current_user, r.rolsuper, r.rolbypassrls " +
        "FROM pg_roles r WHERE r.rolname = current_user";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        // Las sondas son muy frecuentes: sin trazas de Npgsql para no llenar el backend de ruido.
        using var suppressTracing = SuppressInstrumentationScope.Begin();
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand(Sql, connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);

            var database = reader.GetString(0);
            var user = reader.GetString(1);
            var bypassesRls = reader.GetBoolean(2) || reader.GetBoolean(3);
            var data = new Dictionary<string, object>
            {
                ["database"] = database,
                ["user"] = user,
                ["server_version"] = connection.PostgreSqlVersion.ToString(),
            };

            return bypassesRls
                ? new HealthCheckResult(
                    context.Registration.FailureStatus,
                    $"El rol '{user}' es superusuario o tiene BYPASSRLS: RLS no aplicaría. Usa el rol de aplicación.",
                    data: data)
                : HealthCheckResult.Healthy("Conectado con un rol sujeto a RLS.", data);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "PostgreSQL no disponible.", ex);
        }
    }
}
