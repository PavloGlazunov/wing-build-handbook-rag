using Anthropic.Models.Beta.Messages;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Infrastructure.Claude;

public enum ClaudeProvider
{
    /// <summary>Claude on Google Vertex AI: billed to the GCP project, authenticated with ADC like the embeddings.</summary>
    Vertex,

    /// <summary>The Anthropic API, authenticated with an API key.</summary>
    Anthropic,

    /// <summary>Claude on Amazon Bedrock: an API key or the AWS credential chain (section <c>Bedrock</c>).</summary>
    Bedrock,

    /// <summary>Claude on Azure AI Foundry: an API key or Microsoft Entra ID (section <c>Foundry</c>).</summary>
    Foundry,
}

public static class ClaudeProviderExtensions
{
    /// <summary>The platform as the OpenTelemetry GenAI conventions name it (<c>gen_ai.provider.name</c>).</summary>
    public static string GenAiName(this ClaudeProvider provider) => provider switch
    {
        ClaudeProvider.Vertex => "gcp.vertex_ai",
        ClaudeProvider.Bedrock => "aws.bedrock",
        ClaudeProvider.Foundry => "azure.ai.inference",
        _ => "anthropic",
    };
}

public sealed class ClaudeOptions
{
    /// <summary>The model id as the provider names it: Vertex Model Garden id, Bedrock model or inference-profile id, Foundry deployment name.</summary>
    public string Model { get; set; } = "claude-opus-5-5";

    public ClaudeProvider Provider { get; set; } = ClaudeProvider.Vertex;

    /// <summary>Vertex region for Claude; "global" routes to any region with capacity at the base price. Bedrock and Foundry have their own sections.</summary>
    public string Region { get; set; } = "global";

    /// <summary>Optional; when set, chat --debug and eval print what a turn cost.</summary>
    public ClaudePricing? Pricing { get; set; }

    /// <summary>
    /// Model for the one-shot extraction calls (catalog specs, pinouts, datasheet vision); the chat uses <see cref="Model"/>.
    /// Empty means the same model. A cheaper model can be tried here; check it with `eval` and a re-run of the extraction.
    /// </summary>
    public string? ExtractionModel { get; set; }

    /// <summary>Thinking effort of the chat: low, medium or high.</summary>
    public string Effort { get; set; } = "medium";

    /// <summary>
    /// How long the conversation history stays in the prompt cache: "5m" or "1h". A chat where people pause for a few
    /// minutes between questions pays less with "1h" (the write costs 2x instead of 1.25x, the re-writes stop).
    /// </summary>
    public string HistoryCacheTtl { get; set; } = "5m";

    /// <summary>
    /// Model that re-serves a request the safety classifiers refused, on Vertex, Bedrock and Foundry where the server-side
    /// fallback is not offered (the client does it). Name it as the provider does. Empty turns it off. Not set: on Vertex
    /// <see cref="VertexFallbackModel"/>, on Bedrock and Foundry none, because the id differs per platform and a guessed one
    /// would make the re-served request fail. Not used with the Anthropic API, which has server-side fallback.
    /// </summary>
    public string? FallbackModel { get; set; }

    public const string VertexFallbackModel = "claude-opus-4-8";

    /// <summary>The fallback model in effect, or null for none.</summary>
    public string? EffectiveFallbackModel => FallbackModel switch
    {
        null => Provider == ClaudeProvider.Vertex ? VertexFallbackModel : null,
        var model => string.IsNullOrWhiteSpace(model) ? null : model.Trim(),
    };

    /// <summary>The model for extraction calls.</summary>
    public string ExtractionModelOrDefault => string.IsNullOrWhiteSpace(ExtractionModel) ? Model : ExtractionModel;

    public Anthropic.Models.Beta.Messages.Effort ChatEffort => Effort.ToLowerInvariant() switch
    {
        "low" => Anthropic.Models.Beta.Messages.Effort.Low,
        "high" => Anthropic.Models.Beta.Messages.Effort.High,
        "medium" => Anthropic.Models.Beta.Messages.Effort.Medium,
        _ => throw new AdvisorConfigurationException($"Claude:Effort must be low, medium or high, not '{Effort}'."),
    };

    /// <summary>The cache lifetime as the SDK names it.</summary>
    public Ttl CacheTtl => HistoryCacheTtl.Trim().ToLowerInvariant() switch
    {
        "5m" => Ttl.Ttl5m,
        "1h" => Ttl.Ttl1h,
        _ => throw new AdvisorConfigurationException($"Claude:HistoryCacheTtl must be 5m or 1h, not '{HistoryCacheTtl}'."),
    };
}

public static class ClaudeDefaults
{
    /// <summary>Server-side fallback routing for safety-classifier refusals (Opus 5.5 recommendation).</summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";
    public const int MaxTokens = 16000;

    /// <summary>
    /// Adds server-side fallback when the provider offers it. Only the Anthropic API does; on the cloud platforms the
    /// request goes without the beta and <see cref="ClaudeClientFactory.CreateFallbackHandler"/> covers refusals.
    /// </summary>
    public static MessageCreateParams WithServerFallback(MessageCreateParams request, ClaudeOptions options) =>
        options.Provider == ClaudeProvider.Anthropic
            ? request with { Betas = [FallbackBeta], Fallbacks = new Default() }
            : request;
}
