using Anthropic;
using Anthropic.Vertex;

namespace FpvBuildAdvisor.Infrastructure.Claude;

public static class ClaudeClientFactory
{
    public const string EnvironmentVariable = "ANTHROPIC_API_KEY";
    public const string ConfigurationKey = "Anthropic:ApiKey";

    /// <summary>
    /// Vertex: the GCP project and Application Default Credentials (read when the client is built). Anthropic: the
    /// API key from ANTHROPIC_API_KEY, falling back to the configured key (user secrets). A user-secrets key never
    /// touches the shell environment, so tools that also read ANTHROPIC_API_KEY are unaffected.
    /// </summary>
    public static AnthropicClient Create(ClaudeOptions options, string? gcpProjectId, string? configuredKey)
    {
        if (options.Provider == ClaudeProvider.Anthropic)
            return new AnthropicClient { ApiKey = ResolveApiKey(Environment.GetEnvironmentVariable(EnvironmentVariable), configuredKey) };

        if (string.IsNullOrWhiteSpace(gcpProjectId))
            throw new InvalidOperationException(
                "Claude on Vertex needs a GCP project. Set Gcp:ProjectId, or set Claude:Provider to Anthropic and use an API key.");
        return new AnthropicVertexClient(new AnthropicVertexCredentials(options.Region, gcpProjectId));
    }

    public static string ResolveApiKey(string? environmentKey, string? configuredKey)
    {
        if (!string.IsNullOrWhiteSpace(environmentKey)) return environmentKey;
        if (!string.IsNullOrWhiteSpace(configuredKey)) return configuredKey;
        throw new InvalidOperationException(
            $"No Anthropic API key. Set the {EnvironmentVariable} environment variable, or run " +
            $"`dotnet user-secrets set {ConfigurationKey} <key> --project src/FpvBuildAdvisor.Cli`.");
    }
}
