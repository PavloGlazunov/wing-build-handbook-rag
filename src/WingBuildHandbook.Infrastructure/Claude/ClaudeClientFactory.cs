using Anthropic;
using Anthropic.Bedrock;
using Anthropic.Foundry;
using Anthropic.Helpers;
using Anthropic.Vertex;
using Azure.Core;
using Azure.Identity;
using WingBuildHandbook.Core;

namespace WingBuildHandbook.Infrastructure.Claude;

public static class ClaudeClientFactory
{
    public const string EnvironmentVariable = "ANTHROPIC_API_KEY";
    public const string ConfigurationKey = "Anthropic:ApiKey";

    public const string BedrockTokenVariable = "AWS_BEARER_TOKEN_BEDROCK";
    public const string BedrockRegionVariable = "AWS_REGION";
    public const string FoundryKeyVariable = "ANTHROPIC_FOUNDRY_API_KEY";
    public const string FoundryResourceVariable = "ANTHROPIC_FOUNDRY_RESOURCE";

    /// <summary>
    /// Vertex: the GCP project and Application Default Credentials (read when the client is built). Anthropic: the
    /// API key from ANTHROPIC_API_KEY, falling back to the configured key (user secrets). A user-secrets key never
    /// touches the shell environment, so tools that also read ANTHROPIC_API_KEY are unaffected. Bedrock and Foundry:
    /// see <see cref="ResolveBedrockCredentials"/> and <see cref="ResolveFoundryCredentials"/>. Every provider builds
    /// an <see cref="AnthropicClient"/>, so the agent and the extractors do not know which one they talk to.
    /// </summary>
    public static AnthropicClient Create(
        ClaudeOptions options, string? gcpProjectId, string? configuredKey, BedrockOptions? bedrock = null, FoundryOptions? foundry = null)
    {
        switch (options.Provider)
        {
            case ClaudeProvider.Anthropic:
                return new AnthropicClient { ApiKey = ResolveApiKey(Environment.GetEnvironmentVariable(EnvironmentVariable), configuredKey) };
            case ClaudeProvider.Vertex:
                if (string.IsNullOrWhiteSpace(gcpProjectId))
                    throw new AdvisorConfigurationException(
                        "Claude on Vertex needs a GCP project. Set Gcp:ProjectId, or set Claude:Provider to Anthropic, Bedrock or Foundry.");
                var vertexCredentials = new AnthropicVertexCredentials(options.Region, gcpProjectId);
                return CreateFallbackHandler(options) is { } vertexFallback
                    ? new AnthropicVertexClient(vertexCredentials) { Handlers = [vertexFallback] }
                    : new AnthropicVertexClient(vertexCredentials);
            case ClaudeProvider.Bedrock:
                var bedrockCredentials = ResolveBedrockCredentials(
                    bedrock ?? new(), Environment.GetEnvironmentVariable(BedrockTokenVariable), Environment.GetEnvironmentVariable(BedrockRegionVariable));
                return CreateFallbackHandler(options) is { } bedrockFallback
                    ? new AnthropicBedrockClient(bedrockCredentials) { Handlers = [bedrockFallback] }
                    : new AnthropicBedrockClient(bedrockCredentials);
            case ClaudeProvider.Foundry:
                var foundryCredentials = ResolveFoundryCredentials(
                    foundry ?? new(), Environment.GetEnvironmentVariable(FoundryKeyVariable), Environment.GetEnvironmentVariable(FoundryResourceVariable),
                    () => new DefaultAzureCredential());
                return CreateFallbackHandler(options) is { } foundryFallback
                    ? new AnthropicFoundryClient(foundryCredentials) { Handlers = [foundryFallback] }
                    : new AnthropicFoundryClient(foundryCredentials);
            default:
                throw new AdvisorConfigurationException($"Claude:Provider '{options.Provider}' is not supported.");
        }
    }

    /// <summary>
    /// Bedrock credentials. The app's own settings win over the shell environment, so a stale variable left by another
    /// tool cannot override them: <c>Bedrock:ApiKey</c> (else AWS_BEARER_TOKEN_BEDROCK) makes a bearer token, which needs a
    /// region (<c>Bedrock:Region</c>, else AWS_REGION). Without a token the AWS default credential chain is used (access keys,
    /// profile, SSO, role) and its region is the one from AWS_REGION or the profile; <c>Bedrock:Region</c>, if set, must agree
    /// with it, because the SDK signs with the region its credentials carry and cannot be re-aimed. The chain is read again every
    /// few minutes, so temporary credentials (SSO, roles) keep working in a long-running web app.
    /// </summary>
    public static IAnthropicBedrockCredentials ResolveBedrockCredentials(
        BedrockOptions options, string? environmentToken, string? environmentRegion,
        Func<ValueTask<IAnthropicBedrockCredentials?>>? awsChain = null, TimeProvider? time = null)
    {
        var token = FirstNonBlank(options.ApiKey, environmentToken);
        var region = FirstNonBlank(options.Region, environmentRegion);
        if (token is not null)
            return new AnthropicBedrockApiTokenCredentials
            {
                BearerToken = token,
                Region = region ?? throw new AdvisorConfigurationException(
                    $"Claude on Bedrock needs an AWS region. Set Bedrock:Region or the {BedrockRegionVariable} environment variable."),
            };

        var resolve = awsChain ?? (() => AnthropicBedrockCredentialsHelper.FromEnv());
        // Once, synchronously: it fails fast with a clear message and gives the region the client needs to build its URL.
        var first = resolve().AsTask().GetAwaiter().GetResult()
            ?? throw new AdvisorConfigurationException(
                $"No AWS credentials for Claude on Bedrock. Set the user secret Bedrock:ApiKey or the {BedrockTokenVariable} environment variable, " +
                "or sign in the AWS way (aws configure, aws sso login, an instance role).");
        if (!string.IsNullOrWhiteSpace(options.Region) && !string.Equals(options.Region.Trim(), first.Region, StringComparison.OrdinalIgnoreCase))
            throw new AdvisorConfigurationException(
                $"Bedrock:Region is '{options.Region.Trim()}' but the AWS credentials are for '{first.Region}' (AWS_REGION or the profile). " +
                $"Set {BedrockRegionVariable} / the profile region to '{options.Region.Trim()}', or clear Bedrock:Region.");
        return new RefreshingCredentials(first, resolve, ChainRefreshInterval, time ?? TimeProvider.System);
    }

    /// <summary>
    /// Foundry credentials. The app's own settings win over the shell environment: an API key (<c>Foundry:ApiKey</c>, else the
    /// ANTHROPIC_FOUNDRY_API_KEY variable) or, without one, Microsoft Entra ID through <c>DefaultAzureCredential</c>. The resource
    /// is <c>Foundry:Resource</c>, else ANTHROPIC_FOUNDRY_RESOURCE.
    /// </summary>
    public static IAnthropicFoundryCredentials ResolveFoundryCredentials(
        FoundryOptions options, string? environmentKey, string? environmentResource, Func<TokenCredential> entra)
    {
        var resource = FirstNonBlank(options.Resource, environmentResource)
            ?? throw new AdvisorConfigurationException(
                $"Claude on Foundry needs the resource name. Set Foundry:Resource or the {FoundryResourceVariable} environment variable.");
        var key = FirstNonBlank(options.ApiKey, environmentKey);
        return key is not null
            ? new AnthropicFoundryApiKeyCredentials(key, resource)
            : new AnthropicFoundryIdentityTokenCredentials(entra(), resource);
    }

    private static IAnthropicBedrockCredentials? FromAwsChain() => AnthropicBedrockCredentialsHelper.FromEnv().AsTask().GetAwaiter().GetResult();

    private static string? FirstNonBlank(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    /// <summary>How long the credentials read from the AWS chain are used before it is asked again.</summary>
    private static readonly TimeSpan ChainRefreshInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The credentials the AWS chain found, re-read after <c>lifetime</c> so SSO and role sessions that expire do not stop a
    /// long-running host. A failed re-read is retried on the next request; the old credentials stay in use until one succeeds.
    /// </summary>
    private sealed class RefreshingCredentials(
        IAnthropicBedrockCredentials first, Func<ValueTask<IAnthropicBedrockCredentials?>> resolve, TimeSpan lifetime, TimeProvider time)
        : IAnthropicBedrockCredentials
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private volatile IAnthropicBedrockCredentials _current = first;
        private long _resolvedAt = time.GetTimestamp();

        public string Region { get; } = first.Region;

        public async Task Apply(HttpRequestMessage request)
        {
            if (time.GetElapsedTime(Interlocked.Read(ref _resolvedAt)) >= lifetime) await RefreshAsync();
            await _current.Apply(request);
        }

        private async Task RefreshAsync()
        {
            await _gate.WaitAsync();
            try
            {
                if (time.GetElapsedTime(Interlocked.Read(ref _resolvedAt)) < lifetime) return;
                if (await resolve() is { } fresh && string.Equals(fresh.Region, Region, StringComparison.OrdinalIgnoreCase)) _current = fresh;
                Interlocked.Exchange(ref _resolvedAt, time.GetTimestamp());
            }
            finally { _gate.Release(); }
        }
    }

    /// <summary>
    /// Vertex, Bedrock and Foundry do not offer server-side fallback, so the SDK handler re-serves a refused request on another model.
    /// Null when <see cref="ClaudeOptions.EffectiveFallbackModel"/> is none. Split out so tests need no Application Default Credentials.
    /// </summary>
    public static BetaRefusalFallbackHandler? CreateFallbackHandler(ClaudeOptions options) =>
        options.EffectiveFallbackModel is { } model
            ? new BetaRefusalFallbackHandler { Fallbacks = [new(model)] }
            : null;

    public static string ResolveApiKey(string? environmentKey, string? configuredKey)
    {
        if (!string.IsNullOrWhiteSpace(environmentKey)) return environmentKey;
        if (!string.IsNullOrWhiteSpace(configuredKey)) return configuredKey;
        throw new AdvisorConfigurationException(
            $"No Anthropic API key. Set the {EnvironmentVariable} environment variable, or run " +
            $"`dotnet user-secrets set {ConfigurationKey} <key> --project src/WingBuildHandbook.Cli`.");
    }
}
