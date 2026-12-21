using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Eval;
using WingBuildHandbook.Infrastructure.Claude;
using WingBuildHandbook.Tests.Catalog;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Eval;

public class CassetteTests
{
    private static BetaMessage Message(string stopReason, string contentJson) =>
        JsonSerializer.Deserialize<BetaMessage>($$$"""
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-5",
             "content":{{{contentJson}}},"stop_reason":"{{{stopReason}}}","stop_sequence":null,
             "usage":{"input_tokens":10,"output_tokens":5,"cache_creation_input_tokens":0,"cache_read_input_tokens":0}}
            """)!;

    private static AdvisorTools Tools(string catalogDir) =>
        new(CatalogStore.Load(catalogDir), new FakeDocStore(), new FakeEmbeddingGenerator());

    private static AdvisorTools Tools() => Tools(CatalogStoreTests.TestCatalogDir);

    /// <summary>A model that calls get_component once and then answers.</summary>
    private static ClaudeConversation ScriptedModel(AdvisorTools tools)
    {
        var responses = new Queue<BetaMessage>(
        [
            Message("tool_use", """[{"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]"""),
            Message("end_turn", """[{"type":"text","text":"Rx на UART2 — підтверджено."}]"""),
        ]);
        return new ClaudeConversation(tools, new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue()));
    }

    private static async Task<Cassette> RecordAsync()
    {
        var tools = Tools();
        var recorder = new RecordingConversation(ScriptedModel(tools), tools);
        var agent = new AdvisorAgent(tools, recorder);
        agent.Reset();
        await agent.AskAsync("де Rx?", CancellationToken.None);
        return recorder.ToCassette("rx-pad", "де Rx?", "test-model", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
    }

    [Fact]
    public async Task Recording_keeps_the_tool_calls_and_the_answer_of_the_turn()
    {
        var cassette = await RecordAsync();

        var exchange = cassette.Exchanges.Should().ContainSingle().Subject;
        exchange.UserMessage.Should().Be("де Rx?");
        exchange.Text.Should().Be("Rx на UART2 — підтверджено.");
        exchange.EndedNormally.Should().BeTrue();
        var call = exchange.ToolCalls.Should().ContainSingle().Subject;
        call.Name.Should().Be("get_component");
        call.Input.GetProperty("id").GetString().Should().Be("matek-f405-wte");
        call.ResultHash.Should().HaveLength(16);
    }

    [Fact]
    public async Task Cassette_survives_a_json_round_trip_and_keeps_non_ascii_text_readable()
    {
        var cassette = await RecordAsync();

        var json = cassette.ToJson();
        var back = Cassette.Parse(json);

        json.Should().Contain("підтверджено").And.NotContain("\\u");
        back.CaseId.Should().Be("rx-pad");
        back.Model.Should().Be("test-model");
        back.RecordedAt.Should().Be(cassette.RecordedAt);
        back.Exchanges.Single().ToolCalls.Single().ResultHash.Should().Be(cassette.Exchanges.Single().ToolCalls.Single().ResultHash);
        back.Exchanges.Single().ToolCalls.Single().Input.GetProperty("id").GetString().Should().Be("matek-f405-wte");
    }

    [Fact]
    public async Task Replay_returns_the_recorded_answer_without_a_model_and_runs_the_tool()
    {
        var cassette = await RecordAsync();
        var tools = Tools();
        tools.TraceInvocations = true;
        var player = new ReplayConversation(cassette, tools);
        var agent = new AdvisorAgent(tools, player);
        agent.Reset();

        var answer = await agent.AskAsync("де Rx?", CancellationToken.None);

        answer.Should().Be("Rx на UART2 — підтверджено.");
        tools.Invocations.Should().ContainSingle().Which.Name.Should().Be("get_component");
        tools.ToolResults.Should().ContainSingle("replay executes the tool, so the grounding check sees its result");
        player.Drift.Should().BeEmpty();
        player.Rounds.Should().Be(2);
        agent.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task Replay_reports_a_tool_whose_result_changed_since_the_recording()
    {
        var cassette = await RecordAsync();
        var changed = Path.Combine(Path.GetTempPath(), "fpv-cassette-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(changed);
        try
        {
            foreach (var file in Directory.GetFiles(CatalogStoreTests.TestCatalogDir))
            {
                var text = File.ReadAllText(file);
                if (Path.GetFileName(file) == "matek-f405-wte.json") text = text.Replace("\"manufacturer\": \"Matek\"", "\"manufacturer\": \"Changed\"");
                File.WriteAllText(Path.Combine(changed, Path.GetFileName(file)), text);
            }
            var tools = Tools(changed);
            var player = new ReplayConversation(cassette, tools);

            await player.SendAsync("де Rx?", CancellationToken.None);

            player.Drift.Should().Equal("get_component");
        }
        finally
        {
            Directory.Delete(changed, true);
        }
    }

    [Fact]
    public async Task Replay_fails_loudly_when_the_agent_asks_for_more_exchanges_than_were_recorded()
    {
        var cassette = await RecordAsync();
        var player = new ReplayConversation(cassette, Tools());
        await player.SendAsync("де Rx?", CancellationToken.None);

        var act = () => player.SendAsync("again", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*rx-pad*record again*");
    }

    [Fact]
    public async Task Clear_rewinds_the_replay_so_a_cassette_can_play_again()
    {
        var cassette = await RecordAsync();
        var player = new ReplayConversation(cassette, Tools());
        await player.SendAsync("де Rx?", CancellationToken.None);

        player.Clear();
        var again = await player.SendAsync("де Rx?", CancellationToken.None);

        again.Text.Should().Be("Rx на UART2 — підтверджено.");
        player.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task Truncate_never_grows_the_replayed_history()
    {
        var cassette = await RecordAsync();
        var player = new ReplayConversation(cassette, Tools());
        await player.SendAsync("де Rx?", CancellationToken.None);

        player.Truncate(0);
        player.HistoryLength.Should().Be(0);
        player.Truncate(5);

        player.HistoryLength.Should().Be(0);
    }

    [Fact]
    public async Task Failed_tool_calls_are_traced_too()
    {
        var tools = Tools();
        tools.TraceInvocations = true;

        var result = await tools.DispatchAsync("no_such_tool", JsonDocument.Parse("{}").RootElement, CancellationToken.None);

        tools.Invocations.Should().ContainSingle().Which.Should().Be(new ToolInvocation("no_such_tool", "{}", result));
        tools.ToolResults.Should().BeEmpty("the grounding check only trusts successful results");
    }

    [Fact]
    public async Task Tools_keep_no_trace_unless_a_recorder_asks_for_it()
    {
        var tools = Tools();
        await tools.DispatchAsync("no_such_tool", JsonDocument.Parse("{}").RootElement, CancellationToken.None);
        tools.Invocations.Should().BeEmpty("a chat or web session must not hold every result twice");

        _ = new RecordingConversation(ScriptedModel(tools), tools);

        tools.TraceInvocations.Should().BeTrue();
    }

    [Fact]
    public void Hash_ignores_search_scores_but_not_the_content()
    {
        const string a = """{"chunks":[{"source":"x.pdf","page":3,"score":0.812,"text":"UART2"}]}""";
        const string sameWithOtherScore = """{"chunks":[{"source":"x.pdf","page":3,"score":0.809,"text":"UART2"}]}""";
        const string otherPage = """{"chunks":[{"source":"x.pdf","page":4,"score":0.812,"text":"UART2"}]}""";

        Cassette.HashResult(a).Should().Be(Cassette.HashResult(sameWithOtherScore));
        Cassette.HashResult(a).Should().NotBe(Cassette.HashResult(otherPage));
        Cassette.HashResult("not json").Should().HaveLength(16);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"caseId":"x","question":"q","exchanges":null}""")]
    [InlineData("""{"caseId":"x","question":"q","exchanges":[{"userMessage":"q","text":"a","endedNormally":true}]}""")]
    public void A_file_that_is_not_a_usable_cassette_is_a_JsonException(string json)
    {
        var act = () => Cassette.Parse(json);

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public async Task Replay_reports_a_user_message_that_differs_from_the_recorded_one()
    {
        var cassette = await RecordAsync();
        var player = new ReplayConversation(cassette, Tools());

        await player.SendAsync("a different question", CancellationToken.None);

        player.Drift.Should().Contain("user message of exchange 1");
    }

    [Fact]
    public async Task Recording_a_new_case_starts_from_an_empty_list()
    {
        var tools = Tools();
        var recorder = new RecordingConversation(ScriptedModel(tools), tools);
        var agent = new AdvisorAgent(tools, recorder);
        agent.Reset();
        await agent.AskAsync("q1", CancellationToken.None);

        agent.Reset();

        recorder.Exchanges.Should().BeEmpty();
        tools.Invocations.Should().BeEmpty();
    }
}
