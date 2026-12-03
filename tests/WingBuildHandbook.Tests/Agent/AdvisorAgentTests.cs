using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Usage;
using WingBuildHandbook.Domain.Catalog;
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
    public async Task Text_answer_is_returned_and_history_has_two_messages()
    {
        var sent = new List<MessageCreateParams>();
        var agent = Agent(new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"Use UART2."}]""")]), sent);

        var answer = await agent.AskAsync("where?", CancellationToken.None);

        answer.Should().Be("Use UART2.");
        sent.Should().ContainSingle();
        sent[0].Messages.Should().ContainSingle();
        agent.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task Finished_turn_is_logged_with_rounds_and_tokens()
    {
        var logger = new ListLogger();
        var responses = new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"ok"}]""")]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue()), logger: logger);

        await agent.AskAsync("q", CancellationToken.None);

        logger.Entries.Should().Contain(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Debug && e.Message.StartsWith("Round 1: stop end_turn"));
        logger.Entries.Should().ContainSingle(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Information)
            .Which.Message.Should().Contain("1 rounds").And.Contain("tokens in 10 / out 5");
    }

    [Fact]
    public async Task Failed_first_call_is_logged_as_one_round()
    {
        var logger = new ListLogger();
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) => throw new HttpRequestException("boom"), logger: logger);

        var act = () => agent.AskAsync("q", CancellationToken.None);

        await act.Should().ThrowAsync<HttpRequestException>();
        logger.Entries.Should().ContainSingle(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning)
            .Which.Message.Should().Contain("1 rounds");
    }

    [Fact]
    public async Task Request_caches_the_conversation_tail_as_well_as_system_and_tools()
    {
        var sent = new List<MessageCreateParams>();
        var agent = Agent(new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"ok"}]""")]), sent);

        await agent.AskAsync("where?", CancellationToken.None);

        var request = sent.Single();
        request.CacheControl.Should().NotBeNull("the top-level breakpoint moves to the last message so history is read from cache");
        request.System!.TryPickBetaTextBlockParams(out var system).Should().BeTrue();
        system!.Single().CacheControl.Should().NotBeNull("one breakpoint on the system block caches the tools in front of it too");
        request.Tools!.Select(t => t.TryPickBetaTool(out var tool) ? tool!.CacheControl : null).Should().AllSatisfy(c => c.Should().BeNull());
    }

    [Theory]
    [InlineData("5m")]
    [InlineData("1h")]
    public async Task Cache_lifetime_of_history_and_system_follows_the_option(string ttl)
    {
        var sent = new List<MessageCreateParams>();
        var options = new ClaudeOptions { HistoryCacheTtl = ttl };
        var agent = ClaudeAdvisor.Create(Tools(), options, (p, _) =>
        {
            sent.Add(p);
            return Task.FromResult(Message("end_turn", """[{"type":"text","text":"ok"}]"""));
        });

        await agent.AskAsync("q", CancellationToken.None);

        var expected = ttl == "1h" ? Anthropic.Models.Beta.Messages.Ttl.Ttl1h : Anthropic.Models.Beta.Messages.Ttl.Ttl5m;
        sent.Single().CacheControl!.Ttl!.Value().Should().Be(expected);
        sent.Single().System!.TryPickBetaTextBlockParams(out var system).Should().BeTrue();
        system!.Single().CacheControl!.Ttl!.Value().Should().Be(expected, "a longer entry may not come after a shorter one");
    }

    [Fact]
    public void Invalid_cache_lifetime_or_effort_is_rejected()
    {
        var ttl = () => new ClaudeOptions { HistoryCacheTtl = "2h" }.CacheTtl;
        var effort = () => new ClaudeOptions { Effort = "max" }.ChatEffort;

        ttl.Should().Throw<InvalidOperationException>().WithMessage("*5m or 1h*");
        new ClaudeOptions { HistoryCacheTtl = " 1H " }.CacheTtl.Should().Be(Anthropic.Models.Beta.Messages.Ttl.Ttl1h);
        effort.Should().Throw<InvalidOperationException>().WithMessage("*low, medium or high*");
    }

    [Fact]
    public async Task Fallback_block_stays_in_the_assistant_turn_that_is_sent_back()
    {
        var sent = new List<MessageCreateParams>();
        var responses = new Queue<BetaMessage>(
        [
            Message("tool_use", """
                [{"type":"fallback","from":{"model":"claude-opus-5-5"},"to":{"model":"claude-opus-4-8"},"trigger":{"type":"refusal","category":"cyber"}},
                 {"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]
                """),
            Message("end_turn", """[{"type":"text","text":"Done."}]"""),
        ]);

        await Agent(responses, sent).AskAsync("q", CancellationToken.None);

        var assistant = JsonSerializer.SerializeToElement(sent[1].Messages[1]).GetProperty("content");
        assistant[0].GetProperty("type").GetString().Should().Be("fallback");
        assistant[0].GetProperty("from").GetProperty("model").GetString().Should().Be("claude-opus-5-5");
        assistant[0].GetProperty("to").GetProperty("model").GetString().Should().Be("claude-opus-4-8");
        assistant[1].GetProperty("type").GetString().Should().Be("tool_use");
    }

    [Fact]
    public async Task Tool_use_round_trips_and_results_go_in_one_user_message()
    {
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

        var answer = await Agent(responses, sent, calls.Add).AskAsync("q", CancellationToken.None);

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
    public async Task Turn_usage_sums_every_round_and_restarts_on_the_next_turn()
    {
        var responses = new Queue<BetaMessage>(
        [
            Message("tool_use", """[{"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]"""),
            Message("end_turn", """[{"type":"text","text":"Done."}]"""),
            Message("end_turn", """[{"type":"text","text":"Again."}]"""),
        ]);
        var agent = Agent(responses, []);

        await agent.AskAsync("q", CancellationToken.None);
        agent.TurnUsage.Should().Be(new TokenUsage(Input: 20, Output: 10, CacheRead: 0, CacheWrite: 0));

        await agent.AskAsync("q2", CancellationToken.None);
        agent.TurnUsage.Should().Be(new TokenUsage(Input: 10, Output: 5, CacheRead: 0, CacheWrite: 0));
    }

    [Fact]
    public async Task Max_tokens_is_flagged_in_the_answer()
    {
        var agent = Agent(new Queue<BetaMessage>([Message("max_tokens", """[{"type":"text","text":"Partial"}]""")]), []);

        var answer = await agent.AskAsync("q", CancellationToken.None);

        answer.Should().StartWith("Partial").And.Contain("max_tokens");
    }

    [Fact]
    public async Task Max_tokens_during_tool_use_does_not_run_tools()
    {
        var calls = new List<ToolCall>();
        var agent = Agent(new Queue<BetaMessage>([Message("max_tokens",
            """[{"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]""")]), [], calls.Add);

        var answer = await agent.AskAsync("q", CancellationToken.None);

        calls.Should().BeEmpty();
        answer.Should().Contain("max_tokens");
    }

    [Fact]
    public async Task Api_failure_rolls_history_back_so_the_next_turn_is_valid()
    {
        var sent = new List<MessageCreateParams>();
        var attempts = 0;
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (p, _) =>
        {
            sent.Add(p);
            if (attempts++ == 0) throw new HttpRequestException("503");
            return Task.FromResult(Message("end_turn", """[{"type":"text","text":"ok"}]"""));
        });

        var act = () => agent.AskAsync("first", CancellationToken.None);
        await act.Should().ThrowAsync<HttpRequestException>();
        agent.HistoryLength.Should().Be(0);

        (await agent.AskAsync("second", CancellationToken.None)).Should().Be("ok");
        sent[1].Messages.Should().ContainSingle();
    }

    [Fact]
    public async Task Tool_exception_becomes_an_error_result_instead_of_breaking_the_loop()
    {
        var throwingStore = new FakeDocStore { SearchFailure = new IOException("connection refused") };
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), throwingStore, new FakeEmbeddingGenerator());
        var sent = new List<MessageCreateParams>();
        var responses = new Queue<BetaMessage>(
        [
            Message("tool_use", """[{"type":"tool_use","id":"tu_1","name":"search_docs","input":{"query":"x"}}]"""),
            Message("end_turn", """[{"type":"text","text":"Qdrant is down."}]"""),
        ]);
        var agent = ClaudeAdvisor.Create(tools, new ClaudeOptions(), (p, _) => { sent.Add(p); return Task.FromResult(responses.Dequeue()); });

        var answer = await agent.AskAsync("q", CancellationToken.None);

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
    public async Task Answer_citing_a_retrieved_chunk_is_grounded()
    {
        var agent = await AgentWithGpsChunk(new Queue<BetaMessage>([Message("tool_use", SearchGps), Message("end_turn", CitedAnswer)]));

        await agent.AskAsync("куди GPS?", CancellationToken.None);

        agent.LastGrounding!.IsClean.Should().BeTrue();
    }

    [Fact]
    public async Task Answer_citing_nothing_retrieved_is_flagged()
    {
        // The second response is the retry, which repeats the citation.
        var agent = await AgentWithGpsChunk(new Queue<BetaMessage>([Message("end_turn", CitedAnswer), Message("end_turn", CitedAnswer)]));

        await agent.AskAsync("куди GPS?", CancellationToken.None);

        agent.LastGrounding!.UnresolvedCitations.Should().Equal("[F405 p.3]");
        agent.LastGrounding.UnsupportedTokens.Should().Equal("TX5", "RX5");
    }

    [Fact]
    public async Task Unresolved_citation_gets_one_retry_and_a_clean_second_answer_replaces_the_first()
    {
        var sent = new List<MessageCreateParams>();
        var retries = 0;
        var responses = new Queue<BetaMessage>(
            [Message("end_turn", CitedAnswer), Message("end_turn", """[{"type":"text","text":"У знайдених джерелах цього немає."}]""")]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (p, _) => { sent.Add(p); return Task.FromResult(responses.Dequeue()); }, onRetry: () => retries++);

        var answer = await agent.AskAsync("куди GPS?", CancellationToken.None);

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
    public async Task Retry_that_cites_as_much_as_before_is_dropped_and_the_first_answer_kept()
    {
        var responses = new Queue<BetaMessage>([Message("end_turn", CitedAnswer), Message("end_turn", CitedAnswer)]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue()));

        var answer = await agent.AskAsync("куди GPS?", CancellationToken.None);

        answer.Should().Be("GPS на TX5/RX5 [F405 p.3].");
        agent.HistoryLength.Should().Be(2, "the retry prompt and its answer are taken back out of the history");
    }

    [Fact]
    public async Task Retry_that_fails_keeps_the_first_answer()
    {
        var calls = 0;
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) =>
            ++calls == 1 ? Task.FromResult(Message("end_turn", CitedAnswer)) : throw new HttpRequestException("boom"));

        var answer = await agent.AskAsync("куди GPS?", CancellationToken.None);

        answer.Should().Be("GPS на TX5/RX5 [F405 p.3].");
        agent.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task Pad_names_and_numbers_are_flagged_but_do_not_trigger_a_retry()
    {
        var sent = new List<MessageCreateParams>();
        var responses = new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"GPS на TX9, живлення 5 V."}]""")]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (p, _) => { sent.Add(p); return Task.FromResult(responses.Dequeue()); });

        await agent.AskAsync("куди GPS?", CancellationToken.None);

        sent.Should().ContainSingle();
        agent.LastGrounding!.UnsupportedTokens.Should().Contain("TX9").And.Contain("5 V");
    }

    [Fact]
    public async Task What_the_user_wrote_backs_a_number_in_the_answer()
    {
        var responses = new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"Регулятор на 35 A підходить."}]""")]);
        var agent = ClaudeAdvisor.Create(Tools(), new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue()));

        await agent.AskAsync("Мій регулятор 35 A, чи підходить?", CancellationToken.None);

        agent.LastGrounding!.IsClean.Should().BeTrue();
    }

    [Fact]
    public async Task Chunk_retrieved_in_an_earlier_turn_still_grounds_a_later_answer()
    {
        var agent = await AgentWithGpsChunk(new Queue<BetaMessage>(
            [Message("tool_use", SearchGps), Message("end_turn", CitedAnswer), Message("end_turn", CitedAnswer)]));

        await agent.AskAsync("куди GPS?", CancellationToken.None);
        await agent.AskAsync("повтори", CancellationToken.None);

        agent.LastGrounding!.IsClean.Should().BeTrue();
    }

    [Fact]
    public async Task Reset_forgets_retrieved_chunks()
    {
        var agent = await AgentWithGpsChunk(new Queue<BetaMessage>(
            [Message("tool_use", SearchGps), Message("end_turn", CitedAnswer), Message("end_turn", CitedAnswer)]));

        await agent.AskAsync("куди GPS?", CancellationToken.None);
        agent.Reset();
        await agent.AskAsync("повтори", CancellationToken.None);

        agent.LastGrounding!.IsClean.Should().BeFalse();
    }
}
