using FluentAssertions;
using FpvBuildAdvisor.Core.Claude;

namespace FpvBuildAdvisor.Tests.Claude;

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
}
