using FluentAssertions;
using WingBuildHandbook.Chat.Ollama;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Tests.Catalog;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Chat;

/// <summary>Opt-in: FPV_OLLAMA_CHAT_TEST=1 and the Ollama container with a tool-calling model (.\podman\ollama.ps1 -Model qwen3:8b).</summary>
public class OllamaConversationIntegrationTests
{
    [SkippableFact]
    public async Task Local_model_answers_a_catalog_question_through_the_tool_loop()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("FPV_OLLAMA_CHAT_TEST") == "1", "set FPV_OLLAMA_CHAT_TEST=1 to run");
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), new FakeDocStore(), new FakeEmbeddingGenerator());
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var conversation = new OllamaConversation(tools, new OllamaChatOptions { Think = false }, () => http);

        var turn = await conversation.SendAsync("Use get_component to read matek-f405-wte and tell me its manufacturer.", CancellationToken.None);

        turn.EndedNormally.Should().BeTrue();
        turn.Text.Should().NotBeNullOrWhiteSpace();
        tools.Invocations.Should().NotBeEmpty("the model is expected to call a tool for this question");
    }
}
