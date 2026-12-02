using Anthropic.Bedrock;
using Anthropic.Foundry;
using Anthropic.Models.Beta.Messages;
using Azure.Core;
using FluentAssertions;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Usage;
using WingBuildHandbook.Infrastructure.Claude;

namespace WingBuildHandbook.Tests.Claude;

public class ClaudeClientFactoryTests
{
    [Fact]
    public void Environment_variable_wins_over_configured_key() =>
        ClaudeClientFactory.ResolveApiKey(environmentKey: "sk-env", configuredKey: "sk-secret").Should().Be("sk-env");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Configured_key_is_used_when_environment_variable_is_blank(string? environmentKey) =>
        ClaudeClientFactory.ResolveApiKey(environmentKey, configuredKey: "sk-secret").Should().Be("sk-secret");

    [Fact]
    public void Missing_key_names_both_ways_to_set_it()
    {
        var act = () => ClaudeClientFactory.ResolveApiKey(environmentKey: null, configuredKey: null);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ANTHROPIC_API_KEY*").And.Message.Should().Contain("Anthropic:ApiKey");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Vertex_without_a_gcp_project_names_the_setting(string? projectId)
    {
        var act = () => ClaudeClientFactory.Create(new ClaudeOptions { Provider = ClaudeProvider.Vertex }, projectId, configuredKey: null);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Gcp:ProjectId*");
    }

    [Fact]
    public void Vertex_is_the_default_provider_and_uses_the_global_endpoint()
    {
        var options = new ClaudeOptions();

        options.Provider.Should().Be(ClaudeProvider.Vertex);
        options.Region.Should().Be("global");
    }

    // Not built through Create: AnthropicVertexCredentials reads Application Default Credentials, which CI does not have.
    [Fact]
    public void Refusals_are_retried_on_the_fallback_model()
    {
        var handler = ClaudeClientFactory.CreateFallbackHandler(new ClaudeOptions { Provider = ClaudeProvider.Vertex });

        handler.Should().NotBeNull();
        handler!.Fallbacks.Should().ContainSingle();
    }

    [Fact]
    public void No_fallback_handler_when_the_model_is_blank() =>
        ClaudeClientFactory.CreateFallbackHandler(new ClaudeOptions { Provider = ClaudeProvider.Vertex, FallbackModel = "" }).Should().BeNull();

    [Fact]
    public void Extraction_model_falls_back_to_the_chat_model()
    {
        new ClaudeOptions { Model = "chat" }.ExtractionModelOrDefault.Should().Be("chat");
        new ClaudeOptions { Model = "chat", ExtractionModel = "cheap" }.ExtractionModelOrDefault.Should().Be("cheap");
    }

    private static MessageCreateParams Request() => new() { Model = "m", MaxTokens = 1, Messages = [] };

    [Fact]
    public void Server_side_fallback_is_requested_from_the_anthropic_api()
    {
        var request = ClaudeDefaults.WithServerFallback(Request(), new ClaudeOptions { Provider = ClaudeProvider.Anthropic });

        request.Betas.Should().ContainSingle();
        request.Fallbacks.Should().NotBeNull();
    }

    [Fact]
    public void Vertex_gets_no_fallback_beta_because_it_does_not_offer_one()
    {
        var request = ClaudeDefaults.WithServerFallback(Request(), new ClaudeOptions { Provider = ClaudeProvider.Vertex });

        request.Betas.Should().BeNullOrEmpty();
        request.Fallbacks.Should().BeNull();
    }

    [Theory]
    [InlineData(ClaudeProvider.Bedrock)]
    [InlineData(ClaudeProvider.Foundry)]
    [InlineData(ClaudeProvider.Vertex)]
    public void The_cloud_platforms_get_no_server_side_fallback(ClaudeProvider provider)
    {
        var request = ClaudeDefaults.WithServerFallback(Request(), new ClaudeOptions { Provider = provider });

        request.Betas.Should().BeNullOrEmpty();
        request.Fallbacks.Should().BeNull();
    }

    [Fact]
    public void Bedrock_configured_key_wins_over_a_token_left_in_the_environment()
    {
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions { ApiKey = "secret", Region = "eu-west-1" }, "stale-env-token", "us-east-1");

        credentials.Should().BeOfType<AnthropicBedrockApiTokenCredentials>().Which.BearerToken.Should().Be("secret");
        credentials.Region.Should().Be("eu-west-1");
    }

    [Fact]
    public void Bedrock_token_from_the_environment_is_used_when_no_key_is_configured()
    {
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions(), "env-token", "us-east-1");

        credentials.Should().BeOfType<AnthropicBedrockApiTokenCredentials>().Which.BearerToken.Should().Be("env-token");
        credentials.Region.Should().Be("us-east-1");
    }

    [Fact]
    public void Bedrock_token_without_a_region_names_the_setting()
    {
        var act = () => ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions { ApiKey = "secret" }, null, " ");

        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Bedrock:Region*AWS_REGION*");
    }

    [Fact]
    public async Task Bedrock_without_a_token_uses_the_aws_chain_and_its_region()
    {
        var chain = new FakeBedrockCredentials("us-east-1");

        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions(), null, null, () => new(chain));

        credentials.Region.Should().Be("us-east-1");
        await credentials.Apply(new HttpRequestMessage());
        chain.Applied.Should().Be(1);
    }

    [Fact]
    public void Bedrock_region_that_disagrees_with_the_aws_chain_is_refused_instead_of_signing_for_the_wrong_region()
    {
        var act = () => ClaudeClientFactory.ResolveBedrockCredentials(
            new BedrockOptions { Region = "eu-west-1" }, null, null, () => new(new FakeBedrockCredentials("us-east-1")));

        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Bedrock:Region*eu-west-1*us-east-1*");
    }

    [Fact]
    public void Bedrock_region_that_agrees_with_the_aws_chain_is_accepted()
    {
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(
            new BedrockOptions { Region = "US-EAST-1" }, null, null, () => new(new FakeBedrockCredentials("us-east-1")));

        credentials.Region.Should().Be("us-east-1");
    }

    [Fact]
    public void Bedrock_without_any_credentials_says_how_to_provide_them()
    {
        var act = () => ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions(), null, "us-east-1", () => new((IAnthropicBedrockCredentials?)null));

        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Bedrock:ApiKey*AWS_BEARER_TOKEN_BEDROCK*");
    }

    [Fact]
    public async Task Bedrock_aws_credentials_are_read_again_after_the_refresh_interval_so_expiring_sessions_keep_working()
    {
        var time = new ManualTime();
        var first = new FakeBedrockCredentials("us-east-1");
        var second = new FakeBedrockCredentials("us-east-1");
        var reads = 0;
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions(), null, null,
            () => new(reads++ == 0 ? first : second), time);

        await credentials.Apply(new HttpRequestMessage());
        time.Advance(TimeSpan.FromMinutes(4));
        await credentials.Apply(new HttpRequestMessage());
        first.Applied.Should().Be(2);
        reads.Should().Be(1);

        time.Advance(TimeSpan.FromMinutes(2));
        await credentials.Apply(new HttpRequestMessage());

        reads.Should().Be(2);
        second.Applied.Should().Be(1);
    }

    [Fact]
    public async Task A_failed_re_read_keeps_the_old_credentials_and_is_retried_on_the_next_request()
    {
        var time = new ManualTime();
        var first = new FakeBedrockCredentials("us-east-1");
        var reads = 0;
        var credentials = ClaudeClientFactory.ResolveBedrockCredentials(new BedrockOptions(), null, null,
            () => reads++ == 1 ? throw new IOException("sso expired") : new(first), time);

        time.Advance(TimeSpan.FromMinutes(6));
        var failed = () => credentials.Apply(new HttpRequestMessage());
        await failed.Should().ThrowAsync<IOException>();
        await credentials.Apply(new HttpRequestMessage());

        reads.Should().Be(3);
        first.Applied.Should().Be(1);
    }

    [Fact]
    public void Foundry_configured_key_and_resource_win_over_the_environment()
    {
        var credentials = ClaudeClientFactory.ResolveFoundryCredentials(
            new FoundryOptions { Resource = "my-resource", ApiKey = "secret" }, "stale-env-key", "env-resource", () => throw new InvalidOperationException("Entra must not be used"));

        credentials.Should().BeOfType<AnthropicFoundryApiKeyCredentials>().Which.ResourceName.Should().Be("my-resource");
    }

    [Fact]
    public void Foundry_without_a_key_uses_entra_and_takes_the_resource_from_the_environment()
    {
        var credentials = ClaudeClientFactory.ResolveFoundryCredentials(new FoundryOptions(), null, "env-resource", () => new NoToken());

        credentials.Should().BeOfType<AnthropicFoundryIdentityTokenCredentials>().Which.ResourceName.Should().Be("env-resource");
    }

    [Fact]
    public void Foundry_without_a_resource_names_the_setting()
    {
        var act = () => ClaudeClientFactory.ResolveFoundryCredentials(new FoundryOptions { ApiKey = "k" }, null, null, () => new NoToken());

        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Foundry:Resource*ANTHROPIC_FOUNDRY_RESOURCE*");
    }

    // Built for real: the clients only hold credentials until the first call, so nothing leaves the machine.
    [Fact]
    public void Bedrock_and_foundry_build_the_same_client_type_the_rest_of_the_code_uses()
    {
        var bedrock = ClaudeClientFactory.Create(new ClaudeOptions { Provider = ClaudeProvider.Bedrock }, null, null,
            bedrock: new BedrockOptions { ApiKey = "k", Region = "us-east-1" });
        var foundry = ClaudeClientFactory.Create(new ClaudeOptions { Provider = ClaudeProvider.Foundry }, null, null,
            foundry: new FoundryOptions { ApiKey = "k", Resource = "r" });

        bedrock.Should().BeOfType<AnthropicBedrockClient>();
        foundry.Should().BeOfType<AnthropicFoundryClient>();
    }

    [Fact]
    public void Fallback_model_defaults_to_the_vertex_id_only_on_vertex()
    {
        new ClaudeOptions { Provider = ClaudeProvider.Vertex }.EffectiveFallbackModel.Should().Be("claude-opus-4-8");
        new ClaudeOptions { Provider = ClaudeProvider.Bedrock }.EffectiveFallbackModel.Should().BeNull();
        new ClaudeOptions { Provider = ClaudeProvider.Foundry }.EffectiveFallbackModel.Should().BeNull();
        ClaudeClientFactory.CreateFallbackHandler(new ClaudeOptions { Provider = ClaudeProvider.Bedrock }).Should().BeNull();
        ClaudeClientFactory.CreateFallbackHandler(new ClaudeOptions { Provider = ClaudeProvider.Foundry }).Should().BeNull();
    }

    [Fact]
    public void An_explicit_fallback_model_is_used_on_bedrock_and_foundry_and_blank_turns_it_off()
    {
        ClaudeClientFactory.CreateFallbackHandler(new ClaudeOptions { Provider = ClaudeProvider.Bedrock, FallbackModel = "anthropic.claude-x" }).Should().NotBeNull();
        ClaudeClientFactory.CreateFallbackHandler(new ClaudeOptions { Provider = ClaudeProvider.Foundry, FallbackModel = "my-deployment" }).Should().NotBeNull();
        new ClaudeOptions { Provider = ClaudeProvider.Vertex, FallbackModel = " " }.EffectiveFallbackModel.Should().BeNull();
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
