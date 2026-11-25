namespace FpvBuildAdvisor.Core.Claude;

public sealed class ClaudeOptions
{
    public string Model { get; set; } = "claude-opus-5-5";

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
}
