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
    public async Task SendAsync_TextAnswer_ReturnsTextAndRequestCarriesModelSystemPromptAndAllTools()
    {
        // Arrange
        var (conversation, handler, _) = Create(Queue(Reply("""{"role":"assistant","content":"Use UART2."}""")),
            new OllamaChatOptions { Model = "qwen3:8b", NumCtx = 8192, Think = false });

        // Act
        var turn = await conversation.SendAsync("where?", CancellationToken.None);

        // Assert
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
    public async Task SendAsync_ThinkOptionNotSet_LeavesThinkOutOfRequest()
    {
        // Arrange
        var (conversation, handler, _) = Create(Queue(Reply("""{"role":"assistant","content":"ok"}""")));

        // Act
        await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        using var body = JsonDocument.Parse(handler.Calls.Single().Body);
        body.RootElement.TryGetProperty("think", out _).Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_ToolCallResponse_RunsToolAndNextRequestCarriesItsResult()
    {
        // Arrange
        var calls = new List<ToolCall>();
        var tools = Tools();
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(
            calls.Count == 0 ? Reply(ToolCallMessage) : Reply("""{"role":"assistant","content":"Rx pads: see the table."}""", promptTokens: 300, outputTokens: 40)));
        var http = new HttpClient(handler);
        var conversation = new OllamaConversation(tools, new OllamaChatOptions(), () => http, calls.Add);

        // Act
        conversation.BeginTurn();
        var turn = await conversation.SendAsync("where is Rx?", CancellationToken.None);

        // Assert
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
    public async Task SendAsync_ArgumentsAsJsonString_ReadsArguments()
    {
        // Arrange
        const string message =
            """{"role":"assistant","content":"","tool_calls":[{"function":{"name":"get_component","arguments":"{\"id\":\"matek-f405-wte\"}"}}]}""";
        var (conversation, _, tools) = Create(Queue(Reply(message), Reply("""{"role":"assistant","content":"done"}""")));

        // Act
        await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        tools.Invocations.Single().Result.Should().Contain("matek-f405-wte").And.NotContain("\"error\"");
    }

    [Fact]
    public async Task SendAsync_UnknownTool_ReportsToModelInsteadOfBreakingLoop()
    {
        // Arrange
        const string message = """{"role":"assistant","content":"","tool_calls":[{"function":{"name":"fly_to_moon","arguments":{}}}]}""";
        var (conversation, handler, _) = Create(Queue(Reply(message), Reply("""{"role":"assistant","content":"sorry"}""")));

        // Act
        var turn = await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        turn.Text.Should().Be("sorry");
        handler.Calls[1].Body.Should().Contain("unknown tool");
    }

    [Fact]
    public async Task SendAsync_ReasoningInThinkTags_DropsReasoningFromAnswer()
    {
        // Arrange
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"<think>hmm\nwhich pad</think>\nUse Tx5."}""")));

        // Act
        var turn = await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        turn.Text.Should().Be("Use Tx5.");
    }

    [Fact]
    public async Task SendAsync_ReasoningCutOffInsideThinkBlock_DoesNotShowReasoningAsAnswer()
    {
        // Arrange
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"<think>The user asks about pads and I should"}""", doneReason: "length")));

        // Act
        var turn = await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        turn.Text.Should().NotContain("think").And.NotContain("The user asks").And.Contain("truncated");
    }

    [Fact]
    public async Task SendAsync_EmptyAnswer_EndsAbnormallyAndLeavesHistoryEmpty()
    {
        // Arrange
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"  "}""")));

        // Act
        var turn = await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().Contain("empty answer");
        conversation.HistoryLength.Should().Be(0);
    }

    [Fact]
    public async Task SendAsync_PromptFillsContextWindow_StopsTurnWithHint()
    {
        // Arrange
        var (conversation, _, tools) = Create(Queue(Reply("""{"role":"assistant","content":"made up"}""", promptTokens: 16000)),
            new OllamaChatOptions { NumCtx = 16384 });

        // Act
        var turn = await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().Contain("context full").And.Contain("OllamaChat:NumCtx");
        turn.Text.Should().NotContain("made up", "an answer written from a cut prompt is not trusted");
        conversation.HistoryLength.Should().Be(0);
    }

    [Fact]
    public async Task SendAsync_PromptWellInsideWindow_EndsNormally()
    {
        // Arrange
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"ok"}""", promptTokens: 9000)),
            new OllamaChatOptions { NumCtx = 16384 });

        // Act
        var turn = await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        turn.EndedNormally.Should().BeTrue();
    }

    [Fact]
    public async Task SendAsync_CutOffToolCall_DropsTurn()
    {
        // Arrange
        var (conversation, _, _) = Create(Queue(Reply(ToolCallMessage, doneReason: "length")));

        // Act
        var turn = await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().Contain("truncated");
        conversation.HistoryLength.Should().Be(0, "a call that was cut off cannot run, so nothing of the turn stays in the history");
    }

    [Fact]
    public async Task SendAsync_CutOffAnswer_KeepsAnswerAndReportsTruncation()
    {
        // Arrange
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"Part of an ans"}""", doneReason: "length")));

        // Act
        var turn = await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().StartWith("Part of an ans").And.Contain("truncated");
        conversation.HistoryLength.Should().Be(2);
    }

    [Fact]
    public async Task SendAsync_ModelNeverStopsCallingTools_CutsTurnAfterRoundLimit()
    {
        // Arrange
        var responses = new Queue<HttpResponseMessage>(Enumerable.Range(0, OllamaConversation.MaxToolRounds).Select(_ => FakeHttpHandler.Json(Reply(ToolCallMessage))));
        var (conversation, handler, _) = Create(responses);

        // Act
        var turn = await conversation.SendAsync("q", CancellationToken.None);

        // Assert
        turn.EndedNormally.Should().BeFalse();
        turn.Text.Should().Contain("too many tool rounds");
        handler.Calls.Should().HaveCount(OllamaConversation.MaxToolRounds);
    }

    [Fact]
    public async Task SendAsync_ModelMissing_ThrowsHttpRequestExceptionWithPullHint()
    {
        // Arrange
        var (conversation, _, _) = Create(new Queue<HttpResponseMessage>([FakeHttpHandler.Json("""{"error":"model 'qwen3:8b' not found"}""", HttpStatusCode.NotFound)]));

        // Act
        var act = () => conversation.SendAsync("q", CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<HttpRequestException>()).Which.Message.Should().Contain("ollama.ps1 -Model qwen3:8b");
    }

    [Fact]
    public async Task TruncateAndClear_AfterTwoTurns_ShortenHistory()
    {
        // Arrange
        var (conversation, _, _) = Create(Queue(Reply("""{"role":"assistant","content":"a"}"""), Reply("""{"role":"assistant","content":"b"}""")));
        await conversation.SendAsync("one", CancellationToken.None);
        await conversation.SendAsync("two", CancellationToken.None);

        // Act
        conversation.Truncate(2);
        var truncatedLength = conversation.HistoryLength;
        conversation.Clear();

        // Assert
        truncatedLength.Should().Be(2);
        conversation.HistoryLength.Should().Be(0);
    }

    [Fact]
    public void OllamaConversation_EndpointNotHttpUrl_ThrowsAdvisorConfigurationException()
    {
        // Arrange
        var tools = Tools();

        // Act
        var act = () => new OllamaConversation(tools, new OllamaChatOptions { Endpoint = "localhost:11434" }, () => new HttpClient());

        // Assert
        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*OllamaChat:Endpoint*");
    }

    [Fact]
    public async Task AskAsync_LocalConversationWithUnresolvedCitation_GroundsAnswerAndKeepsFirstAnswerHistory()
    {
        // Arrange
        var (conversation, _, tools) = Create(Queue(
            Reply("""{"role":"assistant","content":"See [nothing.pdf p.9] for Tx5."}"""),
            Reply("""{"role":"assistant","content":"Again: [nothing.pdf p.9]."}""")));
        var agent = new AdvisorAgent(tools, conversation);

        // Act
        var answer = await agent.AskAsync("q", CancellationToken.None);

        // Assert
        answer.Should().Contain("nothing.pdf");
        agent.HistoryLength.Should().Be(2, "the retry did not improve on the first answer, so the history went back to it");
        agent.LastGrounding.Should().NotBeNull();
        agent.LastGrounding!.IsClean.Should().BeFalse("the citation matches no retrieved page, so the plumbing around a local model flags it like it does for Claude");
    }
}
