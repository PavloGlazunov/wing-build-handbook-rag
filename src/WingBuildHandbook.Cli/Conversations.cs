using Anthropic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Chat.Ollama;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Infrastructure.Claude;

namespace WingBuildHandbook.Cli;

/// <summary>The one place the CLI picks the model behind a command: Claude, or the local Ollama model for <c>--local</c>.</summary>
public static class Conversations
{
    public static IModelConversation Create(
        IServiceProvider services, bool local, AdvisorTools tools, Action<ToolCall>? onToolCall = null, Action<string>? onText = null)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger<AdvisorAgent>();
        // The local model does not stream, so onText is not used for it. The Claude client is only touched for a Claude run.
        return local
            ? services.GetRequiredService<OllamaConversationFactory>().Create(tools, onToolCall, logger)
            : ClaudeAdvisor.CreateConversation(services.GetRequiredService<Lazy<AnthropicClient>>().Value,
                services.GetRequiredService<ClaudeOptions>(), tools, onToolCall, logger, onText);
    }

    /// <summary>The model id a run used, as written into a cassette.</summary>
    public static string ModelName(IServiceProvider services, bool local) =>
        local ? services.GetRequiredService<OllamaConversationFactory>().Model : services.GetRequiredService<ClaudeOptions>().Model;
}
