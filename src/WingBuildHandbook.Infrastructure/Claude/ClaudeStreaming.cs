using System.Runtime.CompilerServices;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace WingBuildHandbook.Infrastructure.Claude;

/// <summary>Sends a request and hands the answer's text to a callback while it is still being written.</summary>
public static class ClaudeStreaming
{
    /// <summary>
    /// Without a callback this is a plain request. With one the request is streamed: every text delta goes to
    /// <paramref name="onText"/> as it arrives, and the finished message is built from the same events, so the caller gets
    /// exactly what a non-streaming request would have returned.
    /// </summary>
    public static async Task<BetaMessage> SendAsync(AnthropicClient client, MessageCreateParams request, Action<string>? onText, CancellationToken ct)
    {
        if (onText is null) return await client.Beta.Messages.Create(request, ct);
        return await client.Beta.Messages.CreateStreaming(request, ct).Tee(onText, ct).Aggregate();
    }

    /// <summary>Passes every event on unchanged and reports the text deltas on the way.</summary>
    public static async IAsyncEnumerable<BetaRawMessageStreamEvent> Tee(
        this IAsyncEnumerable<BetaRawMessageStreamEvent> source, Action<string> onText, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var streamEvent in source.WithCancellation(ct))
        {
            ct.ThrowIfCancellationRequested();
            if (streamEvent.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text))
                onText(text.Text);
            yield return streamEvent;
        }
    }
}
