using Anthropic.Bedrock;
using Anthropic.Foundry;
using Anthropic.Models.Beta.Messages;
using Azure.Core;
using FluentAssertions;
using WingBuildHandbook.Core;
using WingBuildHandbook.Infrastructure.Claude;

namespace WingBuildHandbook.Tests.Claude;

public class ClaudeClientFactoryTests
{
    [Fact]
    public void ResolveApiKey_EnvironmentKeyAndConfiguredKey_ReturnsEnvironmentKey()
    {
        // Arrange
        var environmentKey = "sk-env";
        var configuredKey = "sk-secret";

        // Act
        var key = ClaudeClientFactory.ResolveApiKey(environmentKey: environmentKey, configuredKey: configuredKey);

        // Assert
        key.Should().Be("sk-env");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ResolveApiKey_BlankEnvironmentKey_ReturnsConfiguredKey(string? environmentKey)
    {
        // Arrange
        var configuredKey = "sk-secret";

        // Act
        var key = ClaudeClientFactory.ResolveApiKey(environmentKey, configuredKey: configuredKey);

        // Assert
        key.Should().Be("sk-secret");
    }

    [Fact]
    public void ResolveApiKey_NoKeys_ThrowsNamingBothWaysToSetIt()
    {
        // Arrange
        string? environmentKey = null;
        string? configuredKey = null;

        // Act
        var act = () => ClaudeClientFactory.ResolveApiKey(environmentKey: environmentKey, configuredKey: configuredKey);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ANTHROPIC_API_KEY*").And.Message.Should().Contain("Anthropic:ApiKey");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Create_VertexWithoutGcpProject_ThrowsNamingTheSetting(string? projectId)
    {
        // Arrange
        var options = new ClaudeOptions { Provider = ClaudeProvider.Vertex };

        // Act
        var act = () => ClaudeClientFactory.Create(options, projectId, configuredKey: null);

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("*Gcp:ProjectId*");
    }

    [Fact]
    public void ClaudeOptions_Defaults_UseVertexProviderAndGlobalEndpoint()
    {
        // Arrange
        var options = new ClaudeOptions();

        // Act
        var provider = options.Provider;
        var region = options.Region;

        // Assert
        provider.Should().Be(ClaudeProvider.Vertex);
        region.Should().Be("global");
    }

    // Not built through Create: AnthropicVertexCredentials reads Application Default Credentials, which CI does not have.
    [Fact]
    public void CreateFallbackHandler_VertexProvider_ReturnsHandlerWithSingleFallback()
    {
        // Arrange
        var options = new ClaudeOptions { Provider = ClaudeProvider.Vertex };

        // Act
        var handler = ClaudeClientFactory.CreateFallbackHandler(options);

        // Assert
        handler.Should().NotBeNull();
        handler!.Fallbacks.Should().ContainSingle();
    }

    [Fact]
    public void CreateFallbackHandler_BlankFallbackModel_ReturnsNull()
    {
        // Arrange
        var options = new ClaudeOptions { Provider = ClaudeProvider.Vertex, FallbackModel = "" };

        // Act
        var handler = ClaudeClientFactory.CreateFallbackHandler(options);

        // Assert
        handler.Should().BeNull();
    }

    [Fact]
    public void ExtractionModelOrDefault_ExtractionModelNotSet_FallsBackToChatModel()
    {
        // Arrange
        var withoutExtractionModel = new ClaudeOptions { Model = "chat" };
        var withExtractionModel = new ClaudeOptions { Model = "chat", ExtractionModel = "cheap" };

        // Act
        var fallback = withoutExtractionModel.ExtractionModelOrDefault;
        var explicitModel = withExtractionModel.ExtractionModelOrDefault;

        // Assert
        fallback.Should().Be("chat");
        explicitModel.Should().Be("cheap");
    }

    private static MessageCreateParams Request() => new() { Model = "m", MaxTokens = 1, Messages = [] };

    [Fact]
    public void WithServerFallback_AnthropicProvider_RequestsServerSideFallback()
    {
        // Arrange
        var options = new ClaudeOptions { Provider = ClaudeProvider.Anthropic };

        // Act
        var request = ClaudeDefaults.WithServerFallback(Request(), options);

        // Assert
        request.Betas.Should().ContainSingle();
        request.Fallbacks.Should().NotBeNull();
    }

    [Fact]
    public void WithServerFallback_VertexProvider_AddsNoFallbackBeta()
    {
        // Arrange
        var options = new ClaudeOptions { Provider = ClaudeProvider.Vertex };

        // Act
        var request = ClaudeDefaults.WithServerFallback(Request(), options);

        // Assert
        request.Betas.Should().BeNullOrEmpty();
        request.Fallbacks.Should().BeNull();
    }

    [Theory]
    [InlineData(ClaudeProvider.Bedrock)]
    [InlineData(ClaudeProvider.Foundry)]
    [InlineData(ClaudeProvider.Vertex)]
    public void WithServerFallback_CloudPlatformProvider_AddsNoServerSideFallback(ClaudeProvider provider)
    {
        // Arrange
        var options = new ClaudeOptions { Provider = provider };

        // Act
        var request = ClaudeDefaults.WithServerFallback(Request(), options);

        // Assert
        request.Betas.Should().BeNullOrEmpty();
        request.Fallbacks.Should().BeNull();
    }

    [Fact]
    public void ResolveBedrockCredentials_ConfiguredKeyAndStaleEnvironmentToken_ConfiguredKeyWins()
    {
        // Arrange
        var options = new BedrockOptions { ApiKey = "secret", Region = "eu-west-1" };

        // Act
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(options, "stale-env-token", "us-east-1");

        // Assert
        credentials.Should().BeOfType<AnthropicBedrockApiTokenCredentials>().Which.BearerToken.Should().Be("secret");
        credentials.Region.Should().Be("eu-west-1");
    }

    [Fact]
    public void ResolveBedrockCredentials_NoConfiguredKey_UsesEnvironmentToken()
    {
        // Arrange
        var options = new BedrockOptions();

        // Act
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(options, "env-token", "us-east-1");

        // Assert
        credentials.Should().BeOfType<AnthropicBedrockApiTokenCredentials>().Which.BearerToken.Should().Be("env-token");
        credentials.Region.Should().Be("us-east-1");
    }

    [Fact]
    public void ResolveBedrockCredentials_TokenWithoutRegion_ThrowsNamingTheSetting()
    {
        // Arrange
        var options = new BedrockOptions { ApiKey = "secret" };

        // Act
        var act = () => ClaudeClientFactory.ResolveBedrockCredentials(options, null, " ");

        // Assert
        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Bedrock:Region*AWS_REGION*");
    }

    [Fact]
    public async Task ResolveBedrockCredentials_NoToken_UsesAwsChainAndItsRegion()
    {
        // Arrange
        var chain = new FakeBedrockCredentials("us-east-1");

        // Act
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions(), null, null, () => new(chain));
        await credentials.Apply(new HttpRequestMessage());

        // Assert
        credentials.Region.Should().Be("us-east-1");
        chain.Applied.Should().Be(1);
    }

    [Fact]
    public void ResolveBedrockCredentials_RegionDisagreesWithAwsChain_ThrowsInsteadOfSigningForWrongRegion()
    {
        // Arrange
        var options = new BedrockOptions { Region = "eu-west-1" };

        // Act
        var act = () => ClaudeClientFactory.ResolveBedrockCredentials(
            options, null, null, () => new(new FakeBedrockCredentials("us-east-1")));

        // Assert
        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Bedrock:Region*eu-west-1*us-east-1*");
    }

    [Fact]
    public void ResolveBedrockCredentials_RegionAgreesWithAwsChain_IsAccepted()
    {
        // Arrange
        var options = new BedrockOptions { Region = "US-EAST-1" };

        // Act
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(
            options, null, null, () => new(new FakeBedrockCredentials("us-east-1")));

        // Assert
        credentials.Region.Should().Be("us-east-1");
    }

    [Fact]
    public void ResolveBedrockCredentials_NoCredentialsAtAll_ThrowsSayingHowToProvideThem()
    {
        // Arrange
        var options = new BedrockOptions();

        // Act
        var act = () => ClaudeClientFactory.ResolveBedrockCredentials(options, null, "us-east-1", () => new((IAnthropicBedrockCredentials?)null));

        // Assert
        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Bedrock:ApiKey*AWS_BEARER_TOKEN_BEDROCK*");
    }

    [Fact]
    public async Task ResolveBedrockCredentials_RefreshIntervalElapsed_ReadsAwsCredentialsAgain()
    {
        // Arrange
        var time = new ManualTime();
        var first = new FakeBedrockCredentials("us-east-1");
        var second = new FakeBedrockCredentials("us-east-1");
        var reads = 0;
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions(), null, null,
            () => new(reads++ == 0 ? first : second), time);

        // Act
        await credentials.Apply(new HttpRequestMessage());
        time.Advance(TimeSpan.FromMinutes(4));
        await credentials.Apply(new HttpRequestMessage());
        var firstAppliedBeforeRefresh = first.Applied;
        var readsBeforeRefresh = reads;

        time.Advance(TimeSpan.FromMinutes(2));
        await credentials.Apply(new HttpRequestMessage());

        // Assert
        firstAppliedBeforeRefresh.Should().Be(2);
        readsBeforeRefresh.Should().Be(1);
        reads.Should().Be(2);
        second.Applied.Should().Be(1);
    }

    [Fact]
    public async Task ResolveBedrockCredentials_FailedReRead_KeepsOldCredentialsAndRetriesOnNextRequest()
    {
        // Arrange
        var time = new ManualTime();
        var first = new FakeBedrockCredentials("us-east-1");
        var reads = 0;
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions(), null, null,
            () => reads++ == 1 ? throw new IOException("sso expired") : new(first), time);

        // Act
        time.Advance(TimeSpan.FromMinutes(6));
        var failed = () => credentials.Apply(new HttpRequestMessage());
        var failure = await Record.ExceptionAsync(failed);
        await credentials.Apply(new HttpRequestMessage());

        // Assert
        failure.Should().BeAssignableTo<IOException>();
        reads.Should().Be(3);
        first.Applied.Should().Be(1);
    }

    [Fact]
    public void ResolveFoundryCredentials_ConfiguredKeyAndResource_WinOverEnvironment()
    {
        // Arrange
        var options = new FoundryOptions { Resource = "my-resource", ApiKey = "secret" };

        // Act
        var credentials = ClaudeClientFactory.ResolveFoundryCredentials(
            options, "stale-env-key", "env-resource", () => throw new InvalidOperationException("Entra must not be used"));

        // Assert
        credentials.Should().BeOfType<AnthropicFoundryApiKeyCredentials>().Which.ResourceName.Should().Be("my-resource");
    }

    [Fact]
    public void ResolveFoundryCredentials_NoKey_UsesEntraWithResourceFromEnvironment()
    {
        // Arrange
        var options = new FoundryOptions();

        // Act
        var credentials = ClaudeClientFactory.ResolveFoundryCredentials(options, null, "env-resource", () => new NoToken());

        // Assert
        credentials.Should().BeOfType<AnthropicFoundryIdentityTokenCredentials>().Which.ResourceName.Should().Be("env-resource");
    }

    [Fact]
    public void ResolveFoundryCredentials_NoResource_ThrowsNamingTheSetting()
    {
        // Arrange
        var options = new FoundryOptions { ApiKey = "k" };

        // Act
        var act = () => ClaudeClientFactory.ResolveFoundryCredentials(options, null, null, () => new NoToken());

        // Assert
        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Foundry:Resource*ANTHROPIC_FOUNDRY_RESOURCE*");
    }

    // Built for real: the clients only hold credentials until the first call, so nothing leaves the machine.
    [Fact]
    public void Create_BedrockAndFoundry_BuildSameClientTypeTheRestOfTheCodeUses()
    {
        // Arrange
        var bedrockOptions = new BedrockOptions { ApiKey = "k", Region = "us-east-1" };
        var foundryOptions = new FoundryOptions { ApiKey = "k", Resource = "r" };

        // Act
        var bedrock = ClaudeClientFactory.Create(new ClaudeOptions { Provider = ClaudeProvider.Bedrock }, null, null,
            bedrock: bedrockOptions);
        var foundry = ClaudeClientFactory.Create(new ClaudeOptions { Provider = ClaudeProvider.Foundry }, null, null,
            foundry: foundryOptions);

        // Assert
        bedrock.Should().BeOfType<AnthropicBedrockClient>();
        foundry.Should().BeOfType<AnthropicFoundryClient>();
    }

    [Fact]
    public void EffectiveFallbackModel_NoExplicitModel_DefaultsToVertexIdOnlyOnVertex()
    {
        // Arrange
        var vertex = new ClaudeOptions { Provider = ClaudeProvider.Vertex };
        var bedrock = new ClaudeOptions { Provider = ClaudeProvider.Bedrock };
        var foundry = new ClaudeOptions { Provider = ClaudeProvider.Foundry };

        // Act
        var vertexModel = vertex.EffectiveFallbackModel;
        var bedrockModel = bedrock.EffectiveFallbackModel;
        var foundryModel = foundry.EffectiveFallbackModel;
        var bedrockHandler = ClaudeClientFactory.CreateFallbackHandler(bedrock);
        var foundryHandler = ClaudeClientFactory.CreateFallbackHandler(foundry);

        // Assert
        vertexModel.Should().Be("claude-opus-4-8");
        bedrockModel.Should().BeNull();
        foundryModel.Should().BeNull();
        bedrockHandler.Should().BeNull();
        foundryHandler.Should().BeNull();
    }

    [Fact]
    public void CreateFallbackHandler_ExplicitModelOnBedrockAndFoundry_ReturnsHandlerAndBlankTurnsItOff()
    {
        // Arrange
        var bedrock = new ClaudeOptions { Provider = ClaudeProvider.Bedrock, FallbackModel = "anthropic.claude-x" };
        var foundry = new ClaudeOptions { Provider = ClaudeProvider.Foundry, FallbackModel = "my-deployment" };
        var blankVertex = new ClaudeOptions { Provider = ClaudeProvider.Vertex, FallbackModel = " " };

        // Act
        var bedrockHandler = ClaudeClientFactory.CreateFallbackHandler(bedrock);
        var foundryHandler = ClaudeClientFactory.CreateFallbackHandler(foundry);
        var blankVertexModel = blankVertex.EffectiveFallbackModel;

        // Assert
        bedrockHandler.Should().NotBeNull();
        foundryHandler.Should().NotBeNull();
        blankVertexModel.Should().BeNull();
    }

    private sealed class FakeBedrockCredentials(string region) : IAnthropicBedrockCredentials
    {
        public int Applied { get; private set; }

        public string Region => region;

        public Task Apply(HttpRequestMessage request)
        {
            Applied++;
            return Task.CompletedTask;
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    private sealed class NoToken : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => new("t", DateTimeOffset.MaxValue);

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) => new(GetToken(requestContext, cancellationToken));
    }
}
