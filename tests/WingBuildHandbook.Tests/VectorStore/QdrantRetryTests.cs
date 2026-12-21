using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Infrastructure.VectorStore;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.VectorStore;

public class QdrantRetryTests
{
    private static RpcException Failure(StatusCode code) => new(new Status(code, "boom"));

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.ResourceExhausted)]
    public async Task RunAsync_TransientFailure_RepeatsUntilCallSucceeds(StatusCode code)
    {
        // Arrange
        var calls = 0;
        var logger = new ListLogger();

        // Act
        var result = await QdrantRetry.RunAsync(() => ++calls < 3 ? throw Failure(code) : Task.FromResult(42), TimeSpan.Zero, logger, CancellationToken.None);

        // Assert
        result.Should().Be(42);
        calls.Should().Be(3);
        logger.Entries.Should().HaveCount(2).And.OnlyContain(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task RunAsync_FailureOnEveryAttempt_PassesFailureOnAfterMaxAttempts()
    {
        // Arrange
        var calls = 0;

        // Act
        var act = () => QdrantRetry.RunAsync<int>(() => { calls++; throw Failure(StatusCode.Unavailable); }, TimeSpan.Zero, null, CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.Unavailable);
        calls.Should().Be(QdrantRetry.MaxAttempts);
    }

    [Theory]
    [InlineData(StatusCode.InvalidArgument)]
    [InlineData(StatusCode.NotFound)]
    [InlineData(StatusCode.PermissionDenied)]
    public async Task RunAsync_FailureThatWillNotPass_IsNotRepeated(StatusCode code)
    {
        // Arrange
        var calls = 0;

        // Act
        var act = () => QdrantRetry.RunAsync<int>(() => { calls++; throw Failure(code); }, TimeSpan.Zero, null, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<RpcException>();
        calls.Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_CancelledWhileWaitingBetweenAttempts_StopsAfterFirstCall()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var logger = new ListLogger();
        var calls = 0;

        // Act
        var act = () => QdrantRetry.RunAsync<int>(() =>
        {
            calls++;
            cts.Cancel();
            throw Failure(StatusCode.Unavailable);
        }, TimeSpan.FromSeconds(30), logger, cts.Token);

        // Assert
        (await act.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.Unavailable);
        calls.Should().Be(1, "a cancelled call is not repeated");
    }

    [Fact]
    public async Task RunAsync_TransientFailures_LogsAttemptAndWait()
    {
        // Arrange
        var logger = new ListLogger();
        var calls = 0;

        // Act
        await QdrantRetry.RunAsync(() => ++calls < 3 ? throw Failure(StatusCode.Unavailable) : Task.FromResult(1), TimeSpan.FromMilliseconds(1), logger, CancellationToken.None);

        // Assert
        logger.Entries.Select(e => e.Message).Should().Equal(
            "Qdrant call failed (Unavailable); retry 1 of 2 in 1 ms",
            "Qdrant call failed (Unavailable); retry 2 of 2 in 2 ms");
    }
}
