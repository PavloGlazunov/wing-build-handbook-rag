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
    public async Task ToCassette_RecordedTurn_KeepsToolCallsAndAnswer()
    {
        // Arrange

        // Act
        var cassette = await RecordAsync();

        // Assert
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
    public async Task Parse_JsonRoundTrip_KeepsDataAndNonAsciiTextReadable()
    {
        // Arrange
        var cassette = await RecordAsync();

        // Act
        var json = cassette.ToJson();
        var back = Cassette.Parse(json);

        // Assert
        json.Should().Contain("підтверджено").And.NotContain("\\u");
        back.CaseId.Should().Be("rx-pad");
        back.Model.Should().Be("test-model");
        back.RecordedAt.Should().Be(cassette.RecordedAt);
        back.Exchanges.Single().ToolCalls.Single().ResultHash.Should().Be(cassette.Exchanges.Single().ToolCalls.Single().ResultHash);
        back.Exchanges.Single().ToolCalls.Single().Input.GetProperty("id").GetString().Should().Be("matek-f405-wte");
    }

    [Fact]
    public async Task SendAsync_RecordedCassette_ReturnsRecordedAnswerAndRunsTool()
    {
        // Arrange
        var cassette = await RecordAsync();
        var tools = Tools();
        tools.TraceInvocations = true;
        var player = new ReplayConversation(cassette, tools);
        var agent = new AdvisorAgent(tools, player);
        agent.Reset();

        // Act
        var answer = await agent.AskAsync("де Rx?", CancellationToken.None);

        // Assert
        answer.Should().Be("Rx на UART2 — підтверджено.");
        tools.Invocations.Should().ContainSingle().Which.Name.Should().Be("get_component");
        tools.ToolResults.Should().ContainSingle("replay executes the tool, so the grounding check sees its result");
        player.Drift.Should().BeEmpty();
        player.Rounds.Should().Be(2);
        agent.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task SendAsync_ToolResultChangedSinceRecording_ReportsDrift()
    {
        // Arrange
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

            // Act
            await player.SendAsync("де Rx?", CancellationToken.None);

            // Assert
            player.Drift.Should().Equal("get_component");
        }
        finally
        {
            Directory.Delete(changed, true);
        }
    }

    [Fact]
    public async Task SendAsync_MoreExchangesThanRecorded_ThrowsInvalidOperationException()
    {
        // Arrange
        var cassette = await RecordAsync();
        var player = new ReplayConversation(cassette, Tools());
        await player.SendAsync("де Rx?", CancellationToken.None);

        // Act
        var act = () => player.SendAsync("again", CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*rx-pad*record again*");
    }

    [Fact]
    public async Task Clear_AfterReplay_LetsCassettePlayAgain()
    {
        // Arrange
        var cassette = await RecordAsync();
        var player = new ReplayConversation(cassette, Tools());
        await player.SendAsync("де Rx?", CancellationToken.None);

        // Act
        player.Clear();
        var again = await player.SendAsync("де Rx?", CancellationToken.None);

        // Assert
        again.Text.Should().Be("Rx на UART2 — підтверджено.");
        player.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task Truncate_LengthAboveHistory_DoesNotGrowReplayedHistory()
    {
        // Arrange
        var cassette = await RecordAsync();
        var player = new ReplayConversation(cassette, Tools());
        await player.SendAsync("де Rx?", CancellationToken.None);
        player.Truncate(0);
        player.HistoryLength.Should().Be(0);

        // Act
        player.Truncate(5);

        // Assert
        player.HistoryLength.Should().Be(0);
    }

    [Fact]
    public async Task DispatchAsync_UnknownToolWithTracing_TracesFailedCall()
    {
        // Arrange
        var tools = Tools();
        tools.TraceInvocations = true;

        // Act
        var result = await tools.DispatchAsync("no_such_tool", JsonDocument.Parse("{}").RootElement, CancellationToken.None);

        // Assert
        tools.Invocations.Should().ContainSingle().Which.Should().Be(new ToolInvocation("no_such_tool", "{}", result));
        tools.ToolResults.Should().BeEmpty("the grounding check only trusts successful results");
    }

    [Fact]
    public async Task TraceInvocations_NoRecorderAttached_KeepsNoTrace()
    {
        // Arrange
        var tools = Tools();
        await tools.DispatchAsync("no_such_tool", JsonDocument.Parse("{}").RootElement, CancellationToken.None);
        tools.Invocations.Should().BeEmpty("a chat or web session must not hold every result twice");

        // Act
        _ = new RecordingConversation(ScriptedModel(tools), tools);

        // Assert
        tools.TraceInvocations.Should().BeTrue();
    }

    [Fact]
    public void HashResult_ChangedScoreOrChangedContent_IgnoresScoreButNotContent()
    {
        // Arrange
        const string a = """{"chunks":[{"source":"x.pdf","page":3,"score":0.812,"text":"UART2"}]}""";
        const string sameWithOtherScore = """{"chunks":[{"source":"x.pdf","page":3,"score":0.809,"text":"UART2"}]}""";
        const string otherPage = """{"chunks":[{"source":"x.pdf","page":4,"score":0.812,"text":"UART2"}]}""";

        // Act
        var hashA = Cassette.HashResult(a);
        var hashOtherScore = Cassette.HashResult(sameWithOtherScore);
        var hashOtherPage = Cassette.HashResult(otherPage);
        var hashNotJson = Cassette.HashResult("not json");

        // Assert
        hashA.Should().Be(hashOtherScore);
        hashA.Should().NotBe(hashOtherPage);
        hashNotJson.Should().HaveLength(16);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"caseId":"x","question":"q","exchanges":null}""")]
    [InlineData("""{"caseId":"x","question":"q","exchanges":[{"userMessage":"q","text":"a","endedNormally":true}]}""")]
    public void Parse_UnusableCassetteJson_ThrowsJsonException(string json)
    {
        // Arrange

        // Act
        var act = () => Cassette.Parse(json);

        // Assert
        act.Should().Throw<JsonException>();
    }

    [Fact]
    public async Task SendAsync_DifferentUserMessage_ReportsDrift()
    {
        // Arrange
        var cassette = await RecordAsync();
        var player = new ReplayConversation(cassette, Tools());

        // Act
        await player.SendAsync("a different question", CancellationToken.None);

        // Assert
        player.Drift.Should().Contain("user message of exchange 1");
    }

    [Fact]
    public async Task Reset_AfterRecordedTurn_StartsNewCaseFromEmptyList()
    {
        // Arrange
        var tools = Tools();
        var recorder = new RecordingConversation(ScriptedModel(tools), tools);
        var agent = new AdvisorAgent(tools, recorder);
        agent.Reset();
        await agent.AskAsync("q1", CancellationToken.None);

        // Act
        agent.Reset();

        // Assert
        recorder.Exchanges.Should().BeEmpty();
        tools.Invocations.Should().BeEmpty();
    }
}
