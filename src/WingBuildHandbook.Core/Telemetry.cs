using System.Diagnostics;
using System.Diagnostics.Metrics;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Core;

/// <summary>
/// The one <see cref="ActivitySource"/> and <see cref="Meter"/> of the app, named after the OpenTelemetry GenAI semantic conventions: an agent turn
/// (<c>invoke_agent</c>), each model request (<c>chat</c>), each tool call (<c>execute_tool</c>), each document search
/// (<c>retrieval</c>), each text embedding (<c>embeddings</c>) and each rerank (<c>rerank</c>). <see cref="ActivitySource"/> and
/// <see cref="Meter"/> are part of the runtime, so Core takes no package: a span is only created, and a measurement only kept, while a host
/// subscribes (<c>AddWingBuildHandbookTelemetry</c> in Infrastructure), and every helper here accepts the null that
/// <see cref="ActivitySource.StartActivity(string, ActivityKind)"/> returns when nobody listens.
/// Prompts, answers, queries and tool arguments are never put on a span: only names, counts, ids, scores and tokens.
/// </summary>
public static class Telemetry
{
    public const string SourceName = "WingBuildHandbook";

    public static readonly ActivitySource Source = new(SourceName);

    /// <summary>Process-lifetime, like <see cref="Source"/>; the host lists it with <c>AddMeter</c>.</summary>
    private static readonly Meter AppMeter = new(SourceName);

    private static readonly Histogram<long> TokenHistogram = AppMeter.CreateHistogram<long>(
        "gen_ai.client.token.usage", "{token}", "Tokens per model request");

    private static readonly Histogram<double> DurationHistogram = AppMeter.CreateHistogram<double>(
        "gen_ai.client.operation.duration", "s", "Duration of a model request or an embedding call",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.01, 0.02, 0.04, 0.08, 0.16, 0.32, 0.64, 1.28, 2.56, 5.12, 10.24, 20.48, 40.96, 81.92] });

    /// <summary>One agent turn: the question, its tool rounds, the grounding check and a retry if there is one.</summary>
    public static Activity? StartAgentTurn() =>
        Start("invoke_agent " + SourceName, "invoke_agent", ActivityKind.Internal)?.SetTag("gen_ai.agent.name", SourceName);

    /// <summary>One request to a chat model; <paramref name="provider"/> is the GenAI provider name (<c>anthropic</c>, <c>gcp.vertex_ai</c>, <c>ollama</c>, ...).</summary>
    public static Activity? StartChat(string provider, string model) =>
        Start($"chat {model}", "chat", ActivityKind.Client)?.SetTag("gen_ai.provider.name", provider).SetTag("gen_ai.request.model", model);

    public static Activity? StartToolCall(string toolName) =>
        Start($"execute_tool {toolName}", "execute_tool", ActivityKind.Internal)?.SetTag("gen_ai.tool.name", toolName).SetTag("gen_ai.tool.type", "function");

    public static Activity? StartRetrieval() => Start("retrieval", "retrieval", ActivityKind.Internal);

    /// <summary>One call to the embedding model for <paramref name="count"/> texts.</summary>
    public static Activity? StartEmbeddings(string provider, string model, int count) =>
        Start($"embeddings {model}", "embeddings", ActivityKind.Client)?
            .SetTag("gen_ai.provider.name", provider).SetTag("gen_ai.request.model", model).SetTag("fpv.embed.count", count);

    /// <summary>One cross-encoder pass over <paramref name="candidates"/> first-stage hits.</summary>
    public static Activity? StartRerank(int candidates) =>
        Start("rerank", "rerank", ActivityKind.Internal)?.SetTag("fpv.rerank.candidates", candidates);

    /// <summary>
    /// Records a finished model request or embedding call in <c>gen_ai.client.operation.duration</c>; <paramref name="error"/> adds <c>error.type</c>.
    /// Low-cardinality tags only: operation, provider, model.
    /// </summary>
    public static void RecordOperation(string operation, string provider, string model, TimeSpan elapsed, Exception? error = null)
    {
        if (!DurationHistogram.Enabled) return;
        var tags = ModelTags(operation, provider, model);
        if (error is not null) tags.Add("error.type", error.GetType().FullName);
        DurationHistogram.Record(elapsed.TotalSeconds, tags);
    }

    /// <summary>
    /// Records the tokens of one request in <c>gen_ai.client.token.usage</c>, tagged <c>gen_ai.token.type</c>. Like the span tags, <c>input</c> is the
    /// uncached part; the two cache counts are their own types (<c>cache_read</c>, <c>cache_write</c>) so the total stays derivable.
    /// </summary>
    public static void RecordTokens(string provider, string model, TokenUsage usage)
    {
        if (!TokenHistogram.Enabled) return;
        Record("input", usage.Input);
        Record("output", usage.Output);
        Record("cache_read", usage.CacheRead);
        Record("cache_write", usage.CacheWrite);

        void Record(string type, long count)
        {
            if (count == 0) return;
            var tags = ModelTags("chat", provider, model);
            tags.Add("gen_ai.token.type", type);
            TokenHistogram.Record(count, tags);
        }
    }

    private static TagList ModelTags(string operation, string provider, string model) => new()
    {
        { "gen_ai.operation.name", operation },
        { "gen_ai.provider.name", provider },
        { "gen_ai.request.model", model },
    };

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
