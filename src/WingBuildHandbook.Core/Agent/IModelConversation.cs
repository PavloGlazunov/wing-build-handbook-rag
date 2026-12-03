using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Core.Agent;

/// <summary>What one run of the model loop produced: the answer text and whether the model stopped on its own.</summary>
/// <param name="EndedNormally">False when the answer was cut off (max tokens), declined, or the tool rounds ran out.</param>
public sealed record ModelTurn(string Text, bool EndedNormally);

/// <summary>
/// The model side of a conversation, one level above the provider's message types: it keeps the history, runs the tool rounds
/// against <see cref="AdvisorTools"/> and reports the result. <see cref="AdvisorAgent"/> decides what to do with an answer
/// (grounding, retry, rollback) and so never sees a provider SDK; the Claude implementation lives in Infrastructure.
/// </summary>
public interface IModelConversation
{
    /// <summary>Messages in the history. A turn that is taken back leaves this where it started.</summary>
    int HistoryLength { get; }

    /// <summary>Tool rounds (requests) made since <see cref="BeginTurn"/>.</summary>
    int Rounds { get; }

    /// <summary>Tokens of every request made since <see cref="BeginTurn"/>.</summary>
    TokenUsage Usage { get; }

    /// <summary>Starts counting <see cref="Rounds"/> and <see cref="Usage"/> from zero.</summary>
    void BeginTurn();

    /// <summary>Adds the user message and runs the model, executing its tool calls, until it stops.</summary>
    Task<ModelTurn> SendAsync(string userMessage, CancellationToken ct);

    /// <summary>Drops every message after the first <paramref name="historyLength"/>.</summary>
    void Truncate(int historyLength);

    void Clear();
}
