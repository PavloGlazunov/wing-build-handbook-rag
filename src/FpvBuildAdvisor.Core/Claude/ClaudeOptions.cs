namespace FpvBuildAdvisor.Core.Claude;

public sealed class ClaudeOptions
{
    public string Model { get; set; } = "claude-opus-5-5";
}

public static class ClaudeDefaults
{
    /// <summary>Server-side fallback routing for safety-classifier refusals (Opus 5.5 recommendation).</summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";
    public const int MaxTokens = 16000;
}
