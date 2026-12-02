namespace WingBuildHandbook.Infrastructure.Claude;

/// <summary>Where Claude runs when <see cref="ClaudeOptions.Provider"/> is Bedrock (AWS). Section <c>Bedrock</c>.</summary>
public sealed class BedrockOptions
{
    /// <summary>AWS region, e.g. us-east-1. Empty means the AWS_REGION environment variable.</summary>
    public string? Region { get; set; }

    /// <summary>
    /// Bedrock API key (bearer token). Never in appsettings: user secret <c>Bedrock:ApiKey</c> or the AWS_BEARER_TOKEN_BEDROCK
    /// environment variable. Without one, the AWS default credential chain signs the requests (access keys, profile, SSO, role).
    /// </summary>
    public string? ApiKey { get; set; }
}

/// <summary>Where Claude runs when <see cref="ClaudeOptions.Provider"/> is Foundry (Azure AI Foundry). Section <c>Foundry</c>.</summary>
public sealed class FoundryOptions
{
    /// <summary>The Foundry resource name, the subdomain of the endpoint. Empty means ANTHROPIC_FOUNDRY_RESOURCE.</summary>
    public string? Resource { get; set; }

    /// <summary>
    /// API key. Never in appsettings: user secret <c>Foundry:ApiKey</c> or the ANTHROPIC_FOUNDRY_API_KEY environment variable.
    /// Without one, Microsoft Entra ID is used (<c>DefaultAzureCredential</c>: az login, managed identity, environment).
    /// </summary>
    public string? ApiKey { get; set; }
}
