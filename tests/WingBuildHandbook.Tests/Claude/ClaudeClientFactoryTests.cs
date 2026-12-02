using Anthropic.Models.Beta.Messages;
using FluentAssertions;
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
}
