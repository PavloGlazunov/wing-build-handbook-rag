using Anthropic;

namespace FpvBuildAdvisor.Core.Claude;

public static class ClaudeClientFactory
{
    /// <summary>Reads ANTHROPIC_API_KEY from the environment (SDK default) and fails early when it is missing.</summary>
    public static AnthropicClient Create()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
            throw new InvalidOperationException("ANTHROPIC_API_KEY environment variable is not set.");
        return new AnthropicClient();
    }
}
