using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Usage;
using WingBuildHandbook.Infrastructure.Claude;
using WingBuildHandbook.Tests.Catalog;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Agent;

public class AdvisorAgentTests
{
    private static BetaMessage Message(string stopReason, string contentJson) =>
        JsonSerializer.Deserialize<BetaMessage>($$$"""
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-5",
             "content":{{{contentJson}}},"stop_reason":"{{{stopReason}}}","stop_sequence":null,
             "usage":{"input_tokens":10,"output_tokens":5,"cache_creation_input_tokens":0,"cache_read_input_tokens":0}}
            """)!;

    private static AdvisorTools Tools() =>
        new(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), new FakeDocStore(), new FakeEmbeddingGenerator());

    private static AdvisorAgent Agent(Queue<BetaMessage> responses, List<MessageCreateParams> sent, Action<ToolCall>? onToolCall = null) =>
        ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (p, _) => { sent.Add(p); return Task.FromResult(responses.Dequeue()); }, onToolCall);

    [Fact]
    public async Task AskAsync_TextAnswer_ReturnsTextAndHistoryHasTwoMessages()
    {
        // Arrange
        var sent = new List<MessageCreateParams>();
        var agent = Agent(new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"Use UART2."}]""")]), sent);

        // Act
        var answer = await agent.AskAsync("where?", CancellationToken.None);

        // Assert
        answer.Should().Be("Use UART2.");
        sent.Should().ContainSingle();
        sent[0].Messages.Should().ContainSingle();
        agent.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task AskAsync_FinishedTurn_LogsRoundsAndTokens()
    {
        // Arrange
        var logger = new ListLogger();
        var responses = new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"ok"}]""")]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue()), logger: logger);

        // Act
        await agent.AskAsync("q", CancellationToken.None);

        // Assert
        logger.Entries.Should().Contain(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Debug && e.Message.StartsWith("Round 1: stop end_turn"));
        logger.Entries.Should().ContainSingle(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Information)
            .Which.Message.Should().Contain("1 rounds").And.Contain("tokens in 10 / out 5");
    }

    [Fact]
    public async Task AskAsync_FailedFirstCall_LogsOneRound()
    {
        // Arrange
        var logger = new ListLogger();
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) => throw new HttpRequestException("boom"), logger: logger);

        // Act
        var act = () => agent.AskAsync("q", CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
        logger.Entries.Should().ContainSingle(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning)
            .Which.Message.Should().Contain("1 rounds");
    }

    [Fact]
    public async Task AskAsync_Request_CachesConversationTailAsWellAsSystemAndTools()
    {
        // Arrange
        var sent = new List<MessageCreateParams>();
        var agent = Agent(new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"ok"}]""")]), sent);

        // Act
        await agent.AskAsync("where?", CancellationToken.None);

        // Assert
        var request = sent.Single();
        request.CacheControl.Should().NotBeNull("the top-level breakpoint moves to the last message so history is read from cache");
        request.System!.TryPickBetaTextBlockParams(out var system).Should().BeTrue();
        system!.Single().CacheControl.Should().NotBeNull("one breakpoint on the system block caches the tools in front of it too");
        request.Tools!.Select(t => t.TryPickBetaTool(out var tool) ? tool!.CacheControl : null).Should().AllSatisfy(c => c.Should().BeNull());
    }

    [Theory]
    [InlineData("5m")]
    [InlineData("1h")]
    public async Task AskAsync_CacheLifetimeOption_AppliesToHistoryAndSystem(string ttl)
    {
        // Arrange
        var sent = new List<MessageCreateParams>();
        var options = new ClaudeOptions { HistoryCacheTtl = ttl };
        var agent = ClaudeAdvisor.Create(Tools(), options, (p, _) =>
        {
            sent.Add(p);
            return Task.FromResult(Message("end_turn", """[{"type":"text","text":"ok"}]"""));
        });

        // Act
        await agent.AskAsync("q", CancellationToken.None);

        // Assert
        var expected = ttl == "1h" ? Anthropic.Models.Beta.Messages.Ttl.Ttl1h : Anthropic.Models.Beta.Messages.Ttl.Ttl5m;
        sent.Single().CacheControl!.Ttl!.Value().Should().Be(expected);
        sent.Single().System!.TryPickBetaTextBlockParams(out var system).Should().BeTrue();
        system!.Single().CacheControl!.Ttl!.Value().Should().Be(expected, "a longer entry may not come after a shorter one");
    }

    [Fact]
    public void CacheTtlAndChatEffort_InvalidValues_ThrowInvalidOperationException()
    {
        // Arrange
        var invalidTtlOptions = new ClaudeOptions { HistoryCacheTtl = "2h" };
        var paddedTtlOptions = new ClaudeOptions { HistoryCacheTtl = " 1H " };
        var invalidEffortOptions = new ClaudeOptions { Effort = "max" };

        // Act
        var ttl = () => invalidTtlOptions.CacheTtl;
        var effort = () => invalidEffortOptions.ChatEffort;
        var paddedTtl = paddedTtlOptions.CacheTtl;

        // Assert
        ttl.Should().Throw<InvalidOperationException>().WithMessage("*5m or 1h*");
        paddedTtl.Should().Be(Anthropic.Models.Beta.Messages.Ttl.Ttl1h);
        effort.Should().Throw<InvalidOperationException>().WithMessage("*low, medium or high*");
    }

    [Fact]
    public async Task AskAsync_FallbackBlock_StaysInAssistantTurnSentBack()
    {
        // Arrange
        var sent = new List<MessageCreateParams>();
        var responses = new Queue<BetaMessage>(
        [
            Message("tool_use", """
                [{"type":"fallback","from":{"model":"claude-opus-5-5"},"to":{"model":"claude-opus-4-8"},"trigger":{"type":"refusal","category":"cyber"}},
                 {"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]
                """),
            Message("end_turn", """[{"type":"text","text":"Done."}]"""),
        ]);

        // Act
        await Agent(responses, sent).AskAsync("q", CancellationToken.None);

        // Assert
        var assistant = JsonSerializer.SerializeToElement(sent[1].Messages[1]).GetProperty("content");
        assistant[0].GetProperty("type").GetString().Should().Be("fallback");
        assistant[0].GetProperty("from").GetProperty("model").GetString().Should().Be("claude-opus-5-5");
        assistant[0].GetProperty("to").GetProperty("model").GetString().Should().Be("claude-opus-4-8");
        assistant[1].GetProperty("type").GetString().Should().Be("tool_use");
    }

    [Fact]
    public async Task AskAsync_ToolUse_RoundTripsAndPutsResultsInOneUserMessage()
    {
        // Arrange
        var sent = new List<MessageCreateParams>();
        var calls = new List<ToolCall>();
        var responses = new Queue<BetaMessage>(
        [
            Message("tool_use", """
                [{"type":"text","text":"Looking up."},
                 {"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}},
                 {"type":"tool_use","id":"tu_2","name":"get_component","input":{"id":"nope"}}]
                """),
            Message("end_turn", """[{"type":"text","text":"Done."}]"""),
        ]);

        // Act
        var answer = await Agent(responses, sent, calls.Add).AskAsync("q", CancellationToken.None);

        // Assert
        answer.Should().Be("Done.");
        calls.Select(c => c.Name).Should().Equal("get_component", "get_component");
        sent.Should().HaveCount(2);
        var second = sent[1].Messages;
        second.Should().HaveCount(3); // user, assistant(tool_use), user(tool_results)
        var toolResults = JsonSerializer.SerializeToElement(second[2]);
        toolResults.GetProperty("content").GetArrayLength().Should().Be(2);
        toolResults.GetProperty("content")[1].GetProperty("is_error").GetBoolean().Should().BeTrue(); // 'nope' not found
    }

    [Fact]
    public async Task TurnUsage_ToolRoundsThenNextTurn_SumsEveryRoundAndRestartsPerTurn()
    {
        // Arrange
        var responses = new Queue<BetaMessage>(
        [
            Message("tool_use", """[{"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]"""),
            Message("end_turn", """[{"type":"text","text":"Done."}]"""),
            Message("end_turn", """[{"type":"text","text":"Again."}]"""),
        ]);
        var agent = Agent(responses, []);

        // Act
        await agent.AskAsync("q", CancellationToken.None);
        var firstTurnUsage = agent.TurnUsage;
        await agent.AskAsync("q2", CancellationToken.None);
        var secondTurnUsage = agent.TurnUsage;

        // Assert
        firstTurnUsage.Should().Be(new TokenUsage(Input: 20, Output: 10, CacheRead: 0, CacheWrite: 0));
        secondTurnUsage.Should().Be(new TokenUsage(Input: 10, Output: 5, CacheRead: 0, CacheWrite: 0));
    }

    [Fact]
    public async Task AskAsync_MaxTokens_FlagsTruncationInAnswer()
    {
        // Arrange
        var agent = Agent(new Queue<BetaMessage>([Message("max_tokens", """[{"type":"text","text":"Partial"}]""")]), []);

        // Act
        var answer = await agent.AskAsync("q", CancellationToken.None);

        // Assert
        answer.Should().StartWith("Partial").And.Contain("max_tokens");
    }

    [Fact]
    public async Task AskAsync_MaxTokensDuringToolUse_DoesNotRunTools()
    {
        // Arrange
        var calls = new List<ToolCall>();
        var agent = Agent(new Queue<BetaMessage>([Message("max_tokens",
            """[{"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]""")]), [], calls.Add);

        // Act
        var answer = await agent.AskAsync("q", CancellationToken.None);

        // Assert
        calls.Should().BeEmpty();
        answer.Should().Contain("max_tokens");
    }

    [Fact]
    public async Task AskAsync_ApiFailure_RollsHistoryBackSoNextTurnIsValid()
    {
        // Arrange
        var sent = new List<MessageCreateParams>();
        var attempts = 0;
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (p, _) =>
        {
            sent.Add(p);
            if (attempts++ == 0) throw new HttpRequestException("503");
            return Task.FromResult(Message("end_turn", """[{"type":"text","text":"ok"}]"""));
        });

        // Act
        var act = () => agent.AskAsync("first", CancellationToken.None);
        var failure = await Record.ExceptionAsync(act);
        var historyAfterFailure = agent.HistoryLength;
        var secondAnswer = await agent.AskAsync("second", CancellationToken.None);

        // Assert
        failure.Should().BeAssignableTo<HttpRequestException>();
        historyAfterFailure.Should().Be(0);
        secondAnswer.Should().Be("ok");
        sent[1].Messages.Should().ContainSingle();
    }

    [Fact]
    public async Task AskAsync_ToolThrowsIOException_SendsErrorResultInsteadOfBreakingLoop()
    {
        // Arrange
        var throwingStore = new FakeDocStore { SearchFailure = new IOException("connection refused") };
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), throwingStore, new FakeEmbeddingGenerator());
        var sent = new List<MessageCreateParams>();
        var responses = new Queue<BetaMessage>(
        [
            Message("tool_use", """[{"type":"tool_use","id":"tu_1","name":"search_docs","input":{"query":"x"}}]"""),
            Message("end_turn", """[{"type":"text","text":"Qdrant is down."}]"""),
        ]);
        var agent = ClaudeAdvisor.Create(tools, new ClaudeOptions(), (p, _) => { sent.Add(p); return Task.FromResult(responses.Dequeue()); });

        // Act
        var answer = await agent.AskAsync("q", CancellationToken.None);

        // Assert
        answer.Should().Be("Qdrant is down.");
        var result = JsonSerializer.SerializeToElement(sent[1].Messages[2]).GetProperty("content")[0];
        result.GetProperty("is_error").GetBoolean().Should().BeTrue();
        result.GetProperty("content").GetString().Should().Contain("connection refused");
    }

    private static async Task<AdvisorAgent> AgentWithGpsChunk(Queue<BetaMessage> responses)
    {
        var store = new FakeDocStore();
        await store.UpsertAsync(
            [new Core.VectorStore.DocChunk("GPS pads: TX5 RX5 4V5", "F405-WTE_Manual.pdf", 3, 0, Core.Ingest.DocType.Diagram, "matek-f405-wte")],
            [[1f]], CancellationToken.None);
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), store, new FakeEmbeddingGenerator());
        return ClaudeAdvisor.Create(tools, new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue()));
    }

    private const string SearchGps = """[{"type":"tool_use","id":"tu_1","name":"search_docs","input":{"query":"GPS pads"}}]""";
    private const string CitedAnswer = """[{"type":"text","text":"GPS на TX5/RX5 [F405 p.3]."}]""";

    [Fact]
    public async Task AskAsync_AnswerCitingRetrievedChunk_IsGrounded()
    {
        // Arrange
        var agent = await AgentWithGpsChunk(new Queue<BetaMessage>([Message("tool_use", SearchGps), Message("end_turn", CitedAnswer)]));

        // Act
        await agent.AskAsync("куди GPS?", CancellationToken.None);

        // Assert
        agent.LastGrounding!.IsClean.Should().BeTrue();
    }

    [Fact]
    public async Task AskAsync_AnswerCitingNothingRetrieved_IsFlaggedWithUnresolvedCitation()
    {
        // Arrange
        // The second response is the retry, which repeats the citation.
        var agent = await AgentWithGpsChunk(new Queue<BetaMessage>([Message("end_turn", CitedAnswer), Message("end_turn", CitedAnswer)]));

        // Act
        await agent.AskAsync("куди GPS?", CancellationToken.None);

        // Assert
        agent.LastGrounding!.UnresolvedCitations.Should().Equal("[F405 p.3]");
        agent.LastGrounding.UnsupportedTokens.Should().Equal("TX5", "RX5");
    }

    [Fact]
    public async Task AskAsync_UnresolvedCitation_RetriesOnceAndCleanSecondAnswerReplacesFirst()
    {
        // Arrange
        var sent = new List<MessageCreateParams>();
        var retries = 0;
        var responses = new Queue<BetaMessage>(
            [Message("end_turn", CitedAnswer), Message("end_turn", """[{"type":"text","text":"У знайдених джерелах цього немає."}]""")]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (p, _) => { sent.Add(p); return Task.FromResult(responses.Dequeue()); }, onRetry: () => retries++);

        // Act
        var answer = await agent.AskAsync("куди GPS?", CancellationToken.None);

        // Assert
        answer.Should().Be("У знайдених джерелах цього немає.");
        agent.LastGrounding!.IsClean.Should().BeTrue();
        retries.Should().Be(1);
        sent.Should().HaveCount(2);
        var prompt = JsonSerializer.SerializeToElement(sent[1].Messages[2]).GetProperty("content").GetString();
        prompt.Should().Contain("[F405 p.3]").And.Contain("search_docs");
        agent.HistoryLength.Should().Be(4);
        agent.TurnUsage.Input.Should().Be(20, "both round trips are paid for in the turn");
    }

    [Fact]
    public async Task AskAsync_RetryCitingAsMuchAsBefore_IsDroppedAndFirstAnswerKept()
    {
        // Arrange
        var responses = new Queue<BetaMessage>([Message("end_turn", CitedAnswer), Message("end_turn", CitedAnswer)]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue()));

        // Act
        var answer = await agent.AskAsync("куди GPS?", CancellationToken.None);

        // Assert
        answer.Should().Be("GPS на TX5/RX5 [F405 p.3].");
        agent.HistoryLength.Should().Be(2, "the retry prompt and its answer are taken back out of the history");
    }

    [Fact]
    public async Task AskAsync_RetryThatFails_KeepsFirstAnswer()
    {
        // Arrange
        var calls = 0;
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) =>
            ++calls == 1 ? Task.FromResult(Message("end_turn", CitedAnswer)) : throw new HttpRequestException("boom"));

        // Act
        var answer = await agent.AskAsync("куди GPS?", CancellationToken.None);

        // Assert
        answer.Should().Be("GPS на TX5/RX5 [F405 p.3].");
        agent.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task AskAsync_UnsupportedPadNamesAndNumbers_AreFlaggedWithoutRetry()
    {
        // Arrange
        var sent = new List<MessageCreateParams>();
        var responses = new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"GPS на TX9, живлення 5 V."}]""")]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (p, _) => { sent.Add(p); return Task.FromResult(responses.Dequeue()); });

        // Act
        await agent.AskAsync("куди GPS?", CancellationToken.None);

        // Assert
        sent.Should().ContainSingle();
        agent.LastGrounding!.UnsupportedTokens.Should().Contain("TX9").And.Contain("5 V");
    }

    [Fact]
    public async Task AskAsync_NumberWrittenByUser_BacksNumberInAnswer()
    {
        // Arrange
        var responses = new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"Регулятор на 35 A підходить."}]""")]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue()));

        // Act
        await agent.AskAsync("Мій регулятор 35 A, чи підходить?", CancellationToken.None);

        // Assert
        agent.LastGrounding!.IsClean.Should().BeTrue();
    }

    [Fact]
    public async Task AskAsync_ChunkRetrievedInEarlierTurn_StillGroundsLaterAnswer()
    {
        // Arrange
        var agent = await AgentWithGpsChunk(new Queue<BetaMessage>(
            [Message("tool_use", SearchGps), Message("end_turn", CitedAnswer), Message("end_turn", CitedAnswer)]));

        // Act
        await agent.AskAsync("куди GPS?", CancellationToken.None);
        await agent.AskAsync("повтори", CancellationToken.None);

        // Assert
        agent.LastGrounding!.IsClean.Should().BeTrue();
    }

    [Fact]
    public async Task Reset_AfterChunkWasRetrieved_ForgetsRetrievedChunks()
    {
        // Arrange
        var agent = await AgentWithGpsChunk(new Queue<BetaMessage>(
            [Message("tool_use", SearchGps), Message("end_turn", CitedAnswer), Message("end_turn", CitedAnswer)]));
        await agent.AskAsync("куди GPS?", CancellationToken.None);

        // Act
        agent.Reset();
        await agent.AskAsync("повтори", CancellationToken.None);

        // Assert
        agent.LastGrounding!.IsClean.Should().BeFalse();
    }
}
