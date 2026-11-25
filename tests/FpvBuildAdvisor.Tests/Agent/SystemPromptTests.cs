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

    [Fact]
    public void System_prompt_tells_the_model_how_to_report_range_and_its_limits()
    {
        SystemPrompt.Text.Should().ContainEquivalentOf("radius");
        SystemPrompt.Text.Should().ContainEquivalentOf("limitingFactor");
        SystemPrompt.Text.Should().ContainEquivalentOf("wind");
    }

    [Fact]
    public void System_prompt_sends_wiring_questions_to_plan_wiring_and_keeps_its_output_verbatim()
    {
        SystemPrompt.Text.Should().ContainEquivalentOf("plan_wiring");
        SystemPrompt.Text.Should().ContainEquivalentOf("verbatim");
        SystemPrompt.Text.Should().ContainEquivalentOf("mermaid");
        SystemPrompt.Text.Should().ContainEquivalentOf("not verified");
    }
}
