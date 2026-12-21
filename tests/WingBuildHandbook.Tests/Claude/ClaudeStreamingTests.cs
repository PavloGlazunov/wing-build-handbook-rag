using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using FluentAssertions;
using WingBuildHandbook.Infrastructure.Claude;

namespace WingBuildHandbook.Tests.Claude;

public class ClaudeStreamingTests
{
    private static readonly string[] Events =
    [
        """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-5","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":10,"output_tokens":1}}}""",
        """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""",
        """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Use "}}""",
        """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"UART2."}}""",
        """{"type":"content_block_stop","index":0}""",
        """{"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":5}}""",
        """{"type":"message_stop"}""",
    ];

    private static async IAsyncEnumerable<BetaRawMessageStreamEvent> Stream()
    {
        foreach (var json in Events)
        {
            await Task.Yield();
            yield return JsonSerializer.Deserialize<BetaRawMessageStreamEvent>(json)!;
        }
    }

    [Fact]
    public async Task Tee_TextDeltas_ReportsPiecesAsTheyArriveAndStillBuildsMessage()
    {
        // Arrange
        var pieces = new List<string>();

        // Act
        var message = await Stream().Tee(pieces.Add).Aggregate();

        // Assert
        pieces.Should().Equal("Use ", "UART2.");
        message.Content.Select(b => b.TryPickText(out var t) ? t.Text : "").Should().Equal("Use UART2.");
        message.StopReason!.ToString().Trim('"').Should().Be("end_turn");
    }

    [Fact]
    public async Task Tee_CancellationRequestedInCallback_ThrowsOperationCanceledExceptionAndStopsStream()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var pieces = new List<string>();

        // Act
        var act = async () =>
        {
            await foreach (var _ in Stream().Tee(piece => { pieces.Add(piece); cts.Cancel(); }, cts.Token)) { }
        };

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        pieces.Should().ContainSingle();
    }
}
