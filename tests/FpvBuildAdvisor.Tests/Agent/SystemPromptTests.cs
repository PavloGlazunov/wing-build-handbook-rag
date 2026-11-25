using FluentAssertions;
using FpvBuildAdvisor.Core.Agent;

namespace FpvBuildAdvisor.Tests.Agent;

public class SystemPromptTests
{
    [Fact]
    public void System_prompt_mentions_every_tool_name_and_citation_format()
    {
        foreach (var tool in ToolSchemas.All)
            SystemPrompt.Text.Should().Contain(tool.Name);

        SystemPrompt.Text.Should().Contain("[source p.N]");
    }

    [Fact]
    public void System_prompt_requires_grounding_and_honesty()
    {
        SystemPrompt.Text.Should().ContainEquivalentOf("only from search_docs");
        SystemPrompt.Text.Should().ContainEquivalentOf("say so");
        SystemPrompt.Text.Should().ContainEquivalentOf("same language");
    }
}
