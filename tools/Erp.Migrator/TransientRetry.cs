using Npgsql;

namespace Erp.Migrator;

/// <summary>Reintento con espera exponencial solo para errores transitorios.</summary>
public static class TransientRetry
{
    public static async Task<T> ExecuteAsync<T>(
        Func<int, CancellationToken, Task<T>> action,
        int maxAttempts,
        TimeSpan baseDelay,
        Action<int, Exception, TimeSpan>? onRetry,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action(attempt, cancellationToken);
            }
            catch (Exception ex) when (attempt < maxAttempts && IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                var delay = baseDelay * Math.Pow(2, attempt - 1);
                onRetry?.Invoke(attempt, ex, delay);
                await Task.Delay(delay, cancellationToken);
            }
        }
    }

    /// <summary>Errores de red, timeouts y los que Npgsql marca como transitorios (en la excepción o sus internas).</summary>
    public static bool IsTransient(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is NpgsqlException { IsTransient: true } or TimeoutException or System.Net.Sockets.SocketException)
            {
                return true;
            }
        }

        return false;
    }
}
