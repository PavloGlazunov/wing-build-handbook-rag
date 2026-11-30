using Anthropic.Models.Beta.Messages;

namespace FpvBuildAdvisor.Core.Claude;

public enum ClaudeProvider
{
    /// <summary>Claude on Google Vertex AI: billed to the GCP project, authenticated with ADC like the embeddings.</summary>
    Vertex,

    /// <summary>The Anthropic API, authenticated with an API key.</summary>
    Anthropic,
}

public sealed class ClaudeOptions
{
    /// <summary>The model id as the provider names it (check Vertex Model Garden for its id there).</summary>
    public string Model { get; set; } = "claude-opus-5-5";

    public ClaudeProvider Provider { get; set; } = ClaudeProvider.Vertex;

    /// <summary>Vertex region for Claude; "global" routes to any region with capacity at the base price.</summary>
    public string Region { get; set; } = "global";

    /// <summary>Optional; when set, chat --debug and eval print what a turn cost.</summary>
    public ClaudePricing? Pricing { get; set; }
}

/// <summary>US dollars per million tokens for the configured model, taken from the provider's price list.</summary>
public sealed class ClaudePricing
{
    public decimal InputPerMTok { get; set; }
    public decimal OutputPerMTok { get; set; }
}

public static class ClaudeDefaults
{
    /// <summary>Server-side fallback routing for safety-classifier refusals (Opus 5.5 recommendation).</summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";
    public const int MaxTokens = 16000;

    /// <summary>
    /// Adds server-side fallback when the provider offers it. Vertex AI does not, so a request there goes without
    /// the beta and a refusal simply ends the turn.
    /// </summary>
    public static MessageCreateParams WithServerFallback(MessageCreateParams request, ClaudeOptions options) =>
        options.Provider == ClaudeProvider.Anthropic
            ? request with { Betas = [FallbackBeta], Fallbacks = new Default() }
            : request;
}
