using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using FluentAssertions;
using FpvBuildAdvisor.Core.Agent;
using FpvBuildAdvisor.Core.Catalog;
using FpvBuildAdvisor.Core.Usage;
using FpvBuildAdvisor.Infrastructure.Claude;
using FpvBuildAdvisor.Tests.Catalog;
using FpvBuildAdvisor.Tests.Fakes;

namespace FpvBuildAdvisor.Tests.Agent;

public class ChatSessionTests
{
    private static BetaMessage Message(string stopReason, string contentJson) =>
        JsonSerializer.Deserialize<BetaMessage>($$$"""
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-5",
             "content":{{{contentJson}}},"stop_reason":"{{{stopReason}}}","stop_sequence":null,
             "usage":{"input_tokens":10,"output_tokens":5,"cache_creation_input_tokens":0,"cache_read_input_tokens":0}}
            """)!;

    private static ChatSession Session(Func<MessageCreateParams, CancellationToken, Task<BetaMessage>> send, ClaudeOptions? options = null) =>
        new(new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), new FakeDocStore(), new FakeEmbeddingGenerator()),
            options ?? new ClaudeOptions(), send);

    private static Func<MessageCreateParams, CancellationToken, Task<BetaMessage>> Replies(params BetaMessage[] messages)
    {
        var queue = new Queue<BetaMessage>(messages);
        return (_, _) => Task.FromResult(queue.Dequeue());
    }

    [Fact]
    public async Task A_question_adds_the_user_message_and_the_answer_with_its_tool_calls_and_usage()
    {
        var session = Session(Replies(
            Message("tool_use", """[{"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]"""),
            Message("end_turn", """[{"type":"text","text":"Use UART2."}]""")));

        await session.AskAsync("where?", CancellationToken.None);

        session.Entries.Select(e => e.Role).Should().Equal(ChatRole.User, ChatRole.Assistant);
        session.Entries[0].Text.Should().Be("where?");
        var answer = session.Entries[1];
        answer.Text.Should().Be("Use UART2.");
        answer.ToolCalls.Select(c => c.Name).Should().Equal("get_component");
        answer.Usage.Output.Should().Be(10, "two API rounds of 5 output tokens each");
        answer.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.Zero);
        session.Busy.Should().BeFalse();
        session.PendingToolCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task Cost_is_filled_in_only_when_prices_are_configured()
    {
        var reply = Message("end_turn", """[{"type":"text","text":"ok"}]""");

        var without = Session(Replies(reply));
        await without.AskAsync("q", CancellationToken.None);
        var priced = Session(Replies(reply), new ClaudeOptions { Pricing = new ClaudePricing { InputPerMTok = 10, OutputPerMTok = 100 } });
        await priced.AskAsync("q", CancellationToken.None);

        without.Entries[1].Cost.Should().BeNull();
        priced.Entries[1].Cost.Should().Be((10 * 10m + 5 * 100m) / 1_000_000m);
    }

    [Fact]
    public async Task Tool_calls_are_visible_while_the_turn_is_still_running_and_changes_are_announced()
    {
        var release = new TaskCompletionSource();
        var calls = 0;
        var session = Session(async (_, _) =>
        {
            if (calls++ == 0)
                return Message("tool_use", """[{"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]""");
            await release.Task;
            return Message("end_turn", """[{"type":"text","text":"Done."}]""");
        });
        var changes = 0;
        session.Changed += () => changes++;

        var turn = session.AskAsync("q", CancellationToken.None);
        await Task.Yield();
        SpinWait.SpinUntil(() => session.PendingToolCalls.Count == 1, TimeSpan.FromSeconds(2)).Should().BeTrue();

        session.Busy.Should().BeTrue();
        session.PendingToolCalls.Single().Name.Should().Be("get_component");
        changes.Should().BeGreaterThan(0);
        release.SetResult();
        await turn;
        session.Busy.Should().BeFalse();
    }

    [Fact]
    public async Task A_failing_request_becomes_an_error_entry_and_the_session_stays_usable()
    {
        var attempts = 0;
        var session = Session((_, _) => attempts++ == 0
            ? throw new InvalidOperationException("no api key")
            : Task.FromResult(Message("end_turn", """[{"type":"text","text":"back"}]""")));

        await session.AskAsync("first", CancellationToken.None);
        await session.AskAsync("second", CancellationToken.None);

        session.Entries.Select(e => e.Role).Should().Equal(ChatRole.User, ChatRole.Error, ChatRole.User, ChatRole.Assistant);
        session.Entries[1].Text.Should().Contain("no api key");
        session.Busy.Should().BeFalse();
    }

    [Fact]
    public async Task Blank_questions_are_ignored()
    {
        var session = Session((_, _) => throw new InvalidOperationException("must not be called"));

        await session.AskAsync("   ", CancellationToken.None);

        session.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task A_second_question_while_busy_is_ignored()
    {
        var release = new TaskCompletionSource();
        var session = Session(async (_, _) =>
        {
            await release.Task;
            return Message("end_turn", """[{"type":"text","text":"ok"}]""");
        });

        var first = session.AskAsync("one", CancellationToken.None);
        await session.AskAsync("two", CancellationToken.None);
        release.SetResult();
        await first;

        session.Entries.Where(e => e.Role == ChatRole.User).Select(e => e.Text).Should().Equal("one");
    }

    [Fact]
    public async Task Reset_clears_the_entries_and_the_agent_history()
    {
        var sent = new List<MessageCreateParams>();
        var session = Session((p, _) => { sent.Add(p); return Task.FromResult(Message("end_turn", """[{"type":"text","text":"ok"}]""")); });
        await session.AskAsync("one", CancellationToken.None);

        session.Reset();
        await session.AskAsync("two", CancellationToken.None);

        session.Entries.Select(e => e.Text).Should().Equal("two", "ok");
        sent.Last().Messages.Should().ContainSingle("the earlier turn must not be sent again after a reset");
    }

    [Fact]
    public async Task Cancellation_is_not_turned_into_an_error_entry()
    {
        using var cts = new CancellationTokenSource();
        var session = Session((_, ct) => { cts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.FromResult<BetaMessage>(null!); });

        var act = () => session.AskAsync("q", cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        session.Entries.Should().NotContain(e => e.Role == ChatRole.Error);
        session.Busy.Should().BeFalse();
    }
}
