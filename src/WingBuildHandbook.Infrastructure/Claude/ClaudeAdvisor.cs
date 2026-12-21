using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Core.Agent;

namespace WingBuildHandbook.Infrastructure.Claude;

/// <summary>Builds the Core agent and chat session on top of the Claude conversation; the one place a host wires them to the SDK.</summary>
public static class ClaudeAdvisor
{
    /// <summary>The Claude conversation alone, for a host that wraps it (the eval recorder) or builds the agent itself.</summary>
    public static ClaudeConversation CreateConversation(
        AnthropicClient client, ClaudeOptions options, AdvisorTools tools, Action<ToolCall>? onToolCall = null, ILogger? logger = null,
        Action<string>? onText = null) =>
        new(tools, options, (p, ct) => ClaudeStreaming.SendAsync(client, p, onText, ct), onToolCall, logger);

    /// <param name="onText">Receives the answer's text while it is written; without it the request is not streamed.</param>
    /// <param name="onRetry">Called before the answer is written again; what <paramref name="onText"/> got so far is void.</param>
    public static AdvisorAgent Create(
        AnthropicClient client, ClaudeOptions options, AdvisorTools tools, Action<ToolCall>? onToolCall = null, ILogger? logger = null,
        Action<string>? onText = null, Action? onRetry = null) =>
        new(tools, CreateConversation(client, options, tools, onToolCall, logger, onText), logger, onRetry);

    /// <summary>Same with the request sender given, so a test can stand in for the API.</summary>
    public static AdvisorAgent Create(
        AdvisorTools tools, ClaudeOptions options, Func<MessageCreateParams, CancellationToken, Task<BetaMessage>> send,
        Action<ToolCall>? onToolCall = null, ILogger? logger = null, Action? onRetry = null) =>
        new(tools, new ClaudeConversation(tools, options, send, onToolCall, logger), logger, onRetry);

    /// <summary>
    /// A chat session that streams: <paramref name="send"/> gets a callback and calls it with each piece of text while the model writes.
    /// A sender that never calls it makes a session without streaming.
    /// </summary>
    public static ChatSession CreateSession(
        AdvisorTools tools, ClaudeOptions options, Func<MessageCreateParams, Action<string>, CancellationToken, Task<BetaMessage>> send,
        ILogger? logger = null, UploadedDatasheetReader? reader = null) =>
        new(tools, options.Pricing,
            (onToolCall, onText) => new ClaudeConversation(tools, options, (request, ct) => send(request, onText, ct), onToolCall, logger),
            logger, reader);
}
