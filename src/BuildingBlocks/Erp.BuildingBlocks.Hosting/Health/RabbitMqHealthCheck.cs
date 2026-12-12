using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Erp.BuildingBlocks.Hosting.Health;

/// <summary>
/// Abre un canal sobre una conexión AMQP reutilizada (una sola por proceso para la sonda, no una por
/// consulta). Cuando Wolverine gestione el transporte, esta sonda podrá usar su conexión.
/// </summary>
internal sealed class RabbitMqHealthCheck(string connectionString, string clientName) : IHealthCheck, IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var connection = await GetConnectionAsync(cancellationToken);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
            var data = new Dictionary<string, object> { ["endpoint"] = connection.Endpoint.ToString() };
            if (connection.ServerProperties?.TryGetValue("version", out var version) == true && version is byte[] bytes)
            {
                data["server_version"] = System.Text.Encoding.UTF8.GetString(bytes);
            }

            return HealthCheckResult.Healthy("Canal AMQP abierto.", data);
        }
        catch (Exception ex) when (ex is BrokerUnreachableException or OperationInterruptedException
                                       or AlreadyClosedException or IOException or TimeoutException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "RabbitMQ no disponible.", ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _lock.Dispose();
    }

    private async Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            var factory = new ConnectionFactory
            {
                Uri = new Uri(connectionString),
                ClientProvidedName = clientName,
                RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
                // La sonda se reconecta sola en la siguiente consulta; la recuperación automática no aporta aquí.
                AutomaticRecoveryEnabled = false,
            };
            _connection = await factory.CreateConnectionAsync(cancellationToken);
            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }
}
