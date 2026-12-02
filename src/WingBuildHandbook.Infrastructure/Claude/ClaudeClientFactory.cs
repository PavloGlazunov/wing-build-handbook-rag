using Anthropic;
using Anthropic.Helpers;
using Anthropic.Vertex;
using WingBuildHandbook.Core;

namespace WingBuildHandbook.Infrastructure.Claude;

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
            throw new AdvisorConfigurationException(
                "Claude on Vertex needs a GCP project. Set Gcp:ProjectId, or set Claude:Provider to Anthropic and use an API key.");
        var credentials = new AnthropicVertexCredentials(options.Region, gcpProjectId);
        var handler = CreateFallbackHandler(options);
        return handler is null
            ? new AnthropicVertexClient(credentials)
            : new AnthropicVertexClient(credentials) { Handlers = [handler] };
    }

    /// <summary>
    /// Vertex does not offer server-side fallback, so the SDK handler re-serves a refused request on another model.
    /// Null when <see cref="ClaudeOptions.FallbackModel"/> is blank. Split out so tests need no Application Default Credentials.
    /// </summary>
    public static BetaRefusalFallbackHandler? CreateFallbackHandler(ClaudeOptions options) =>
        string.IsNullOrWhiteSpace(options.FallbackModel)
            ? null
            : new BetaRefusalFallbackHandler { Fallbacks = [new(options.FallbackModel)] };

    public static string ResolveApiKey(string? environmentKey, string? configuredKey)
    {
        if (!string.IsNullOrWhiteSpace(environmentKey)) return environmentKey;
        if (!string.IsNullOrWhiteSpace(configuredKey)) return configuredKey;
        throw new AdvisorConfigurationException(
            $"No Anthropic API key. Set the {EnvironmentVariable} environment variable, or run " +
            $"`dotnet user-secrets set {ConfigurationKey} <key> --project src/WingBuildHandbook.Cli`.");
    }
}
