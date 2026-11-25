using Anthropic;

namespace FpvBuildAdvisor.Core.Claude;

public static class ClaudeClientFactory
{
    public const string EnvironmentVariable = "ANTHROPIC_API_KEY";
    public const string ConfigurationKey = "Anthropic:ApiKey";

    /// <summary>
    /// Creates the client from ANTHROPIC_API_KEY, falling back to the configured key (user secrets). A user-secrets
    /// key never touches the shell environment, so tools that also read ANTHROPIC_API_KEY are unaffected.
    /// </summary>
    public static AnthropicClient Create(string? configuredKey) =>
        new() { ApiKey = ResolveApiKey(Environment.GetEnvironmentVariable(EnvironmentVariable), configuredKey) };

    public static string ResolveApiKey(string? environmentKey, string? configuredKey)
    {
        if (!string.IsNullOrWhiteSpace(environmentKey)) return environmentKey;
        if (!string.IsNullOrWhiteSpace(configuredKey)) return configuredKey;
        throw new InvalidOperationException(
            $"No Anthropic API key. Set the {EnvironmentVariable} environment variable, or run " +
            $"`dotnet user-secrets set {ConfigurationKey} <key> --project src/FpvBuildAdvisor.Cli`.");
    }
}
