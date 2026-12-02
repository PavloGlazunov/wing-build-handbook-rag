using Grpc.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace WingBuildHandbook.Infrastructure.VectorStore;

/// <summary>Repeats a Qdrant call that failed because the server was busy or briefly unreachable.</summary>
public static class QdrantRetry
{
    public const int MaxAttempts = 3;

    public static readonly TimeSpan DefaultDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>Unavailable (restarting, not reachable), DeadlineExceeded and ResourceExhausted may pass on their own; the rest will not.</summary>
    public static bool IsTransient(RpcException e) =>
        e.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded or StatusCode.ResourceExhausted;

    /// <summary>
    /// Runs <paramref name="action"/>, up to <see cref="MaxAttempts"/> times, waiting <paramref name="delay"/> and then twice as long between
    /// attempts. Only for calls that are safe to repeat: reads, and writes with a fixed id.
    /// </summary>
    public static async Task<T> RunAsync<T>(Func<Task<T>> action, TimeSpan delay, ILogger? logger, CancellationToken ct)
    {
        var log = logger ?? NullLogger.Instance;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (RpcException e) when (IsTransient(e) && attempt < MaxAttempts && !ct.IsCancellationRequested)
            {
                var wait = delay * Math.Pow(2, attempt - 1);
                log.LogWarning("Qdrant call failed ({Status}); retry {Attempt} of {MaxRetries} in {DelayMs} ms",
                    e.StatusCode, attempt, MaxAttempts - 1, (long)wait.TotalMilliseconds);
                await Task.Delay(wait, ct);
            }
        }
    }

    public static async Task RunAsync(Func<Task> action, TimeSpan delay, ILogger? logger, CancellationToken ct) =>
        await RunAsync(async () =>
        {
            await action();
            return true;
        }, delay, logger, ct);
}
