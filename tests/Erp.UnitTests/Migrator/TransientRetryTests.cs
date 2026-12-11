using System.Net.Sockets;
using Erp.Migrator;

namespace Erp.UnitTests.Migrator;

public sealed class TransientRetryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Transient_errors_are_retried_with_exponential_backoff_until_success()
    {
        var delays = new List<TimeSpan>();

        var result = await TransientRetry.ExecuteAsync(
            (attempt, _) => attempt < 3 ? throw new TimeoutException() : Task.FromResult(attempt),
            maxAttempts: 3,
            baseDelay: TimeSpan.FromMilliseconds(1),
            (_, _, delay) => delays.Add(delay),
            Ct);

        result.ShouldBe(3);
        delays.ShouldBe([TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(2)]);
    }

    [Fact]
    public async Task Gives_up_after_the_maximum_attempts()
    {
        var attempts = 0;

        await Should.ThrowAsync<SocketException>(() => TransientRetry.ExecuteAsync<int>(
            (_, _) =>
            {
                attempts++;
                throw new SocketException();
            },
            maxAttempts: 3,
            baseDelay: TimeSpan.FromMilliseconds(1),
            onRetry: null,
            Ct));

        attempts.ShouldBe(3);
    }

    [Fact]
    public async Task Non_transient_errors_are_not_retried()
    {
        var attempts = 0;

        await Should.ThrowAsync<InvalidOperationException>(() => TransientRetry.ExecuteAsync<int>(
            (_, _) =>
            {
                attempts++;
                throw new InvalidOperationException("error de migración");
            },
            maxAttempts: 3,
            baseDelay: TimeSpan.FromMilliseconds(1),
            onRetry: null,
            Ct));

        attempts.ShouldBe(1);
    }

    [Fact]
    public void Transient_detection_looks_at_inner_exceptions()
    {
        TransientRetry.IsTransient(new InvalidOperationException("envoltorio", new TimeoutException())).ShouldBeTrue();
        TransientRetry.IsTransient(new InvalidOperationException("sin causa transitoria")).ShouldBeFalse();
    }
}
