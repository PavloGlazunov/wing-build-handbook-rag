using System.Diagnostics;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Core;

/// <summary>
/// The one <see cref="ActivitySource"/> of the app, named after the OpenTelemetry GenAI semantic conventions: an agent turn
/// (<c>invoke_agent</c>), each model request (<c>chat</c>), each tool call (<c>execute_tool</c>) and each document search
/// (<c>retrieval</c>). <see cref="ActivitySource"/> is part of the runtime, so Core takes no package: a span is only created while a host
/// subscribes (<c>AddWingBuildHandbookTelemetry</c> in Infrastructure), and every helper here accepts the null that
/// <see cref="ActivitySource.StartActivity(string, ActivityKind)"/> returns when nobody listens.
/// Prompts, answers, queries and tool arguments are never put on a span: only names, counts, ids, scores and tokens.
/// </summary>
public static class Telemetry
{
    public const string SourceName = "WingBuildHandbook";

    public static readonly ActivitySource Source = new(SourceName);

    /// <summary>One agent turn: the question, its tool rounds, the grounding check and a retry if there is one.</summary>
    public static Activity? StartAgentTurn() =>
        Start("invoke_agent " + SourceName, "invoke_agent", ActivityKind.Internal)?.SetTag("gen_ai.agent.name", SourceName);

    /// <summary>One request to a chat model; <paramref name="provider"/> is the GenAI provider name (<c>anthropic</c>, <c>gcp.vertex_ai</c>, <c>ollama</c>, ...).</summary>
    public static Activity? StartChat(string provider, string model) =>
        Start($"chat {model}", "chat", ActivityKind.Client)?.SetTag("gen_ai.provider.name", provider).SetTag("gen_ai.request.model", model);

    public static Activity? StartToolCall(string toolName) =>
        Start($"execute_tool {toolName}", "execute_tool", ActivityKind.Internal)?.SetTag("gen_ai.tool.name", toolName).SetTag("gen_ai.tool.type", "function");

    public static Activity? StartRetrieval() => Start("retrieval", "retrieval", ActivityKind.Internal);

    /// <summary>Tokens of one request or one turn. Input is the uncached part, as the API reports it; the cache counts have their own tags.</summary>
    public static Activity? RecordUsage(this Activity? activity, TokenUsage usage) => activity?
        .SetTag("gen_ai.usage.input_tokens", usage.Input)
        .SetTag("gen_ai.usage.output_tokens", usage.Output)
        .SetTag("gen_ai.usage.cache_read.input_tokens", usage.CacheRead)
        .SetTag("gen_ai.usage.cache_creation.input_tokens", usage.CacheWrite);

    /// <summary>Marks the span failed with the exception type and message (the stack trace stays in the log).</summary>
    public static Activity? Fail(this Activity? activity, Exception e) => activity?
        .SetTag("error.type", e.GetType().FullName)
        .SetStatus(ActivityStatusCode.Error, e.Message);

    private static Activity? Start(string name, string operation, ActivityKind kind) =>
        Source.StartActivity(name, kind)?.SetTag("gen_ai.operation.name", operation);
}
