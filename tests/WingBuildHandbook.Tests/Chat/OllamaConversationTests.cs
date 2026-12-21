using System.Net;
using System.Text.Json;
using FluentAssertions;

using WingBuildHandbook.Chat.Ollama;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Tests.Catalog;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Chat;

public class OllamaConversationTests
{
    private static string Reply(string messageJson, string doneReason = "stop", int promptTokens = 100, int outputTokens = 20) =>
        $$"""{"model":"qwen3:8b","message":{{messageJson}},"done":true,"done_reason":"{{doneReason}}","prompt_eval_count":{{promptTokens}},"eval_count":{{outputTokens}}}""";

    private const string ToolCallMessage =
        """{"role":"assistant","content":"","tool_calls":[{"function":{"name":"get_component","arguments":{"id":"matek-f405-wte"}}}]}""";

    // The call trace is on so a test can see which tools the model called.
    private static AdvisorTools Tools() =>
        new(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), new FakeDocStore(), new FakeEmbeddingGenerator()) { TraceInvocations = true };

    private static (OllamaConversation Conversation, FakeHttpHandler Handler, AdvisorTools Tools) Create(
        Queue<HttpResponseMessage> responses, OllamaChatOptions? options = null)
    {
        var tools = Tools();
        var handler = new FakeHttpHandler((_, _) => responses.Dequeue());
        var http = new HttpClient(handler);
        return (new OllamaConversation(tools, options ?? new OllamaChatOptions(), () => http), handler, tools);
    }

    private static Queue<HttpResponseMessage> Queue(params string[] bodies) =>
        new(bodies.Select(b => FakeHttpHandler.Json(b)));

    [Fact]
    public async Task Text_answer_is_returned_and_the_request_carries_model_system_prompt_and_all_tools()
    {
        var (conversation, handler, _) = Create(Queue(Reply("""{"role":"assistant","content":"Use UART2."}""")),
            new OllamaChatOptions { Model = "qwen3:8b", NumCtx = 8192, Think = false });

        var turn = await conversation.SendAsync("where?", CancellationToken.None);

        turn.Should().Be(new ModelTurn("Use UART2.", true));
        conversation.HistoryLength.Should().Be(2);
        var call = handler.Calls.Should().ContainSingle().Subject;
        call.Request.RequestUri!.AbsolutePath.Should().Be("/api/chat");
        using var body = JsonDocument.Parse(call.Body);
        var root = body.RootElement;
        root.GetProperty("model").GetString().Should().Be("qwen3:8b");
        root.GetProperty("stream").GetBoolean().Should().BeFalse();
        root.GetProperty("think").GetBoolean().Should().BeFalse();
        root.GetProperty("options").GetProperty("num_ctx").GetInt32().Should().Be(8192);
        var messages = root.GetProperty("messages").EnumerateArray().ToList();
        messages[0].GetProperty("role").GetString().Should().Be("system");
        messages[0].GetProperty("content").GetString().Should().Be(SystemPrompt.Text);
        messages[1].GetProperty("content").GetString().Should().Be("where?");
        root.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString())
            .Should().BeEquivalentTo(ToolSchemas.All.Select(t => t.Name));
    }

    [Fact]
    public async Task Think_is_left_out_of_the_request_unless_set()
    {
        var (conversation, handler, _) = Create(Queue(Reply("""{"role":"assistant","content":"ok"}""")));

        await conversation.SendAsync("q", CancellationToken.None);

        using var body = JsonDocument.Parse(handler.Calls.Single().Body);
        body.RootElement.TryGetProperty("think", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Tool_call_runs_the_tool_and_the_next_request_carries_its_result()
    {
        var calls = new List<ToolCall>();
        var tools = Tools();
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(
            calls.Count == 0 ? Reply(ToolCallMessage) : Reply("""{"role":"assistant","content":"Rx pads: see the table."}""", promptTokens: 300, outputTokens: 40)));
        var http = new HttpClient(handler);
        var conversation = new OllamaConversation(tools, new OllamaChatOptions(), () => http, calls.Add);

        conversation.BeginTurn();
        var turn = await conversation.SendAsync("where is Rx?", CancellationToken.None);

        turn.Text.Should().Be("Rx pads: see the table.");
        turn.EndedNormally.Should().BeTrue();
        calls.Should().ContainSingle().Which.Name.Should().Be("get_component");
        tools.Invocations.Should().ContainSingle().Which.InputJson.Should().Contain("matek-f405-wte");
        conversation.Rounds.Should().Be(2);
        conversation.Usage.Input.Should().Be(400);
        conversation.Usage.Output.Should().Be(60);
        conversation.HistoryLength.Should().Be(4, "user, assistant with the call, tool result, assistant answer");

        handler.Calls.Should().HaveCount(2);
        using var second = JsonDocument.Parse(handler.Calls[1].Body);
        var messages = second.RootElement.GetProperty("messages").EnumerateArray().ToList();
        messages.Select(m => m.GetProperty("role").GetString()).Should().Equal("system", "user", "assistant", "tool");
        messages[2].GetProperty("tool_calls")[0].GetProperty("function").GetProperty("arguments").GetProperty("id").GetString().Should().Be("matek-f405-wte");
        messages[3].GetProperty("tool_name").GetString().Should().Be("get_component");
        messages[3].GetProperty("content").GetString().Should().Contain("matek-f405-wte");
    }

    [Fact]
    public async Task Arguments_sent_as_a_json_string_are_read()
    {
        const string message =
            """{"role":"assistant","content":"","tool_calls":[{"function":{"name":"get_component","arguments":"{\"id\":\"matek-f405-wte\"}"}}]}""";
        var (conversation, _, tools) = Create(Queue(Reply(message), Reply("""{"role":"assistant","content":"done"}""")));

        await conversation.SendAsync("q", CancellationToken.None);

        tools.Invocations.Single().Result.Should().Contain("matek-f405-wte").And.NotContain("\"error\"");
    }

    [Fact]
    public async Task Unknown_tool_is_reported_to_the_model_instead_of_breaking_the_loop()
    {
        const string message = """{"role":"assistant","content":"","tool_calls":[{"function":{"name":"fly_to_moon","arguments":{}}}]}""";
        var (conversation, handler, _) = Create(Queue(Reply(message), Reply("""{"role":"assistant","content":"sorry"}""")));

        var turn = await conversation.SendAsync("q", CancellationToken.None);

        turn.Text.Should().Be("sorry");
        handler.Calls[1].Body.Should().Contain("unknown tool");
    }

    [Fact]
    public async Task Reasoning_in_think_tags_is_dropped_from_the_answer()
    {
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"<think>hmm\nwhich pad</think>\nUse Tx5."}""")));

        var turn = await conversation.SendAsync("q", CancellationToken.None);

        turn.Text.Should().Be("Use Tx5.");
    }

    [Fact]
    public async Task Reasoning_cut_off_inside_a_think_block_is_not_shown_as_the_answer()
    {
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"<think>The user asks about pads and I should"}""", doneReason: "length")));

        var turn = await conversation.SendAsync("q", CancellationToken.None);

        turn.Text.Should().NotContain("think").And.NotContain("The user asks").And.Contain("truncated");
    }

    [Fact]
    public async Task Empty_answer_is_not_a_normal_end_and_leaves_no_trace_in_the_history()
    {
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"  "}""")));

        var turn = await conversation.SendAsync("q", CancellationToken.None);

        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().Contain("empty answer");
        conversation.HistoryLength.Should().Be(0);
    }

    [Fact]
    public async Task A_prompt_that_fills_the_context_window_stops_the_turn_with_a_hint()
    {
        var (conversation, _, tools) = Create(Queue(Reply("""{"role":"assistant","content":"made up"}""", promptTokens: 16000)),
            new OllamaChatOptions { NumCtx = 16384 });

        var turn = await conversation.SendAsync("q", CancellationToken.None);

        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().Contain("context full").And.Contain("OllamaChat:NumCtx");
        turn.Text.Should().NotContain("made up", "an answer written from a cut prompt is not trusted");
        conversation.HistoryLength.Should().Be(0);
    }

    [Fact]
    public async Task A_prompt_well_inside_the_window_is_fine()
    {
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"ok"}""", promptTokens: 9000)),
            new OllamaChatOptions { NumCtx = 16384 });

        var turn = await conversation.SendAsync("q", CancellationToken.None);

        turn.EndedNormally.Should().BeTrue();
    }

    [Fact]
    public async Task Cut_off_tool_call_drops_the_turn()
    {
        var (conversation, _, _) = Create(Queue(Reply(ToolCallMessage, doneReason: "length")));

        var turn = await conversation.SendAsync("q", CancellationToken.None);

        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().Contain("truncated");
        conversation.HistoryLength.Should().Be(0, "a call that was cut off cannot run, so nothing of the turn stays in the history");
    }

    [Fact]
    public async Task Cut_off_answer_is_kept_and_reported()
    {
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"Part of an ans"}""", doneReason: "length")));

        var turn = await conversation.SendAsync("q", CancellationToken.None);

        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().StartWith("Part of an ans").And.Contain("truncated");
        conversation.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task A_model_that_never_stops_calling_tools_is_cut_after_the_round_limit()
    {
        var responses = new Queue<HttpResponseMessage>(Enumerable.Range(0, OllamaConversation.MaxToolRounds).Select(_ => FakeHttpHandler.Json(Reply(ToolCallMessage))));
        var (conversation, handler, _) = Create(responses);

        var turn = await conversation.SendAsync("q", CancellationToken.None);

        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().Contain("too many tool rounds");
        handler.Calls.Should().HaveCount(OllamaConversation.MaxToolRounds);
    }

    [Fact]
    public async Task Missing_model_gives_a_hint_how_to_pull_it()
    {
        var (conversation, _, _) = Create(new Queue<HttpResponseMessage>([FakeHttpHandler.Json("""{"error":"model 'qwen3:8b' not found"}""", HttpStatusCode.NotFound)]));

        var act = () => conversation.SendAsync("q", CancellationToken.None);

        (await act.Should().ThrowAsync<HttpRequestException>()).Which.Message.Should().Contain("ollama.ps1 -Model qwen3:8b");
    }

    [Fact]
    public async Task Truncate_and_Clear_shorten_the_history()
    {
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"a"}"""), Reply("""{"role":"assistant","content":"b"}""")));
        await conversation.SendAsync("one", CancellationToken.None);
        await conversation.SendAsync("two", CancellationToken.None);

        conversation.Truncate(2);
        conversation.HistoryLength.Should().Be(2);
        conversation.Clear();

        conversation.HistoryLength.Should().Be(0);
    }

    [Fact]
    public void Endpoint_that_is_not_an_http_url_is_a_configuration_error()
    {
        var act = () => new OllamaConversation(Tools(), new OllamaChatOptions { Endpoint = "localhost:11434" }, () => new HttpClient());

        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*OllamaChat:Endpoint*");
    }

    [Fact]
    public async Task Agent_runs_on_the_local_conversation_and_grounds_its_answer()
    {
        var (conversation, _, tools) = Create(Queue(
            Reply("""{"role":"assistant","content":"See [nothing.pdf p.9] for Tx5."}"""),
            Reply("""{"role":"assistant","content":"Again: [nothing.pdf p.9]."}""")));
        var agent = new AdvisorAgent(tools, conversation);

        var answer = await agent.AskAsync("q", CancellationToken.None);

        answer.Should().Contain("nothing.pdf");
        agent.HistoryLength.Should().Be(2, "the retry did not improve on the first answer, so the history went back to it");
        agent.LastGrounding.Should().NotBeNull();
        agent.LastGrounding!.IsClean.Should().BeFalse("the citation matches no retrieved page, so the plumbing around a local model flags it like it does for Claude");
    }
}
