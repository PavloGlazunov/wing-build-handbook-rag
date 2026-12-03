using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Usage;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Infrastructure.Claude;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Agent;

public class PlanWiringToolTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fpv-wiring").FullName;
    private readonly AdvisorTools _tools;

    public PlanWiringToolTests()
    {
        File.WriteAllText(Path.Combine(_dir, "fc.json"), """
            {"id":"fc","name":"FC","type":"FlightController","powerInput":"BatteryDirect","pinout":{"verified":true,"pads":[
              {"label":"Tx5","function":"UartTx","group":"UART5"},{"label":"Rx5","function":"UartRx","group":"UART5"},
              {"label":"5V","function":"Power","voltageV":5},{"label":"G","function":"Ground"}]}}
            """);
        File.WriteAllText(Path.Combine(_dir, "gps.json"), """
            {"id":"gps","name":"GPS","type":"Gps","powerInput":"Bec5V","needsUart":true,"pinout":{"verified":false,"pads":[
              {"label":"5V","function":"Power","voltageV":5},{"label":"RX","function":"UartRx"},{"label":"TX","function":"UartTx"},{"label":"G","function":"Ground"}]}}
            """);
        _tools = new AdvisorTools(CatalogStore.Load(_dir), new FakeDocStore(), new FakeEmbeddingGenerator());
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<JsonElement> Plan(string partsJson) =>
        JsonDocument.Parse(await _tools.DispatchAsync("plan_wiring", JsonDocument.Parse($$"""{"parts":{{partsJson}}}""").RootElement, CancellationToken.None)).RootElement;

    [Fact]
    public async Task Plan_comes_back_as_markdown_and_mermaid()
    {
        var result = await Plan("""[{"id":"fc","qty":1},{"id":"gps","qty":1}]""");

        var markdown = result.GetProperty("markdown").GetString()!;
        markdown.Should().Contain("| GPS | TX | Rx5 | UART5 data |").And.Contain("| GPS | 5V | 5V | 5 V power |");
        markdown.Should().Contain("not verified").And.Contain("GPS");
        result.GetProperty("mermaid").GetString().Should().StartWith("flowchart LR").And.Contain("TX → Rx5");
    }

    [Fact]
    public async Task Unknown_ids_are_reported_and_the_rest_is_still_planned()
    {
        var result = await Plan("""[{"id":"fc","qty":1},{"id":"gps","qty":1},{"id":"nope","qty":1}]""");

        result.GetProperty("unknownIds").EnumerateArray().Select(e => e.GetString()).Should().Equal("nope");
        result.GetProperty("markdown").GetString().Should().Contain("UART5 data");
    }

    [Fact]
    public async Task Missing_flight_controller_is_explained_in_the_plan_not_thrown()
    {
        var result = await Plan("""[{"id":"gps","qty":1}]""");

        result.GetProperty("markdown").GetString().Should().Contain("No flight controller");
    }

    [Fact]
    public async Task Pads_in_the_plan_count_as_grounded_text_for_the_answer()
    {
        await Plan("""[{"id":"fc","qty":1},{"id":"gps","qty":1}]""");

        _tools.ToolTexts.Should().ContainSingle().Which.Should().Contain("Rx5");

        _tools.ResetConversation();
        _tools.ToolTexts.Should().BeEmpty();
    }

    [Fact]
    public void Schema_takes_only_the_parts_and_adds_no_union_parameters()
    {
        var tool = ToolSchemas.All.Single(t => t.Name == "plan_wiring");
        var schema = JsonDocument.Parse(tool.InputSchemaJson).RootElement;

        schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Should().Equal("parts");
        tool.Description.Should().Contain("pinout").And.Contain("catalog");
    }

    private static BetaMessage Message(string stopReason, string contentJson) =>
        JsonSerializer.Deserialize<BetaMessage>($$$"""
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-5",
             "content":{{{contentJson}}},"stop_reason":"{{{stopReason}}}","stop_sequence":null,
             "usage":{"input_tokens":10,"output_tokens":5,"cache_creation_input_tokens":0,"cache_read_input_tokens":0}}
            """)!;

    [Fact]
    public async Task An_answer_built_from_the_plan_is_not_flagged_as_ungrounded()
    {
        var responses = new Queue<BetaMessage>(
        [
            Message("tool_use", """[{"type":"tool_use","id":"tu_1","name":"plan_wiring","input":{"parts":[{"id":"fc","qty":1},{"id":"gps","qty":1}]}}]"""),
            Message("end_turn", """[{"type":"text","text":"GPS TX goes to Rx5, GPS RX to Tx5 (UART5)."}]"""),
        ]);
        var agent = ClaudeAdvisor.Create(_tools, new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue()));

        await agent.AskAsync("how do I wire the GPS?", CancellationToken.None);

        agent.LastGrounding!.UnsupportedTokens.Should().BeEmpty();
    }
}
