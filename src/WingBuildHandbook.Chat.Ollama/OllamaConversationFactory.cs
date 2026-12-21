using Microsoft.Extensions.Logging;
using WingBuildHandbook.Core.Agent;

namespace WingBuildHandbook.Chat.Ollama;

/// <summary>
/// Creates a conversation per chat or eval case: each one keeps its own history, so it is not itself registered. Lives in DI as a
/// singleton with the options and the HTTP client source (a factory client, so its handler rotates).
/// </summary>
public sealed class OllamaConversationFactory(OllamaChatOptions options, Func<HttpClient> http)
{
    public string Model => options.Model;

    public OllamaConversation Create(AdvisorTools tools, Action<ToolCall>? onToolCall = null, ILogger? logger = null) =>
        new(tools, options, http, onToolCall, logger);
}
