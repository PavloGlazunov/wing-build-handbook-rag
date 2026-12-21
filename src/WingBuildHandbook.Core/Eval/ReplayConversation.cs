using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Core.Eval;

/// <summary>
/// Stands in for the model: each <see cref="SendAsync"/> plays the next recorded exchange. The recorded tool calls run against the
/// real <see cref="AdvisorTools"/>, so tool dispatch, the retrieved chunks and the grounding check see what a live run would;
/// only the model's words are fixed. A tool result that no longer matches the recorded hash is listed in <see cref="Drift"/>:
/// the stored answer was written against other data and the case wants recording again. A user message that differs from the recorded one counts as drift too.
/// </summary>
public sealed class ReplayConversation(Cassette cassette, AdvisorTools tools) : IModelConversation
{
    private readonly List<string> _drift = [];
    private int _next;

    // A real history holds a user and an assistant message per round trip; Truncate only needs the numbers to be consistent.
    private int _history;

    public int HistoryLength => _history;

    public int Rounds { get; private set; }

    public TokenUsage Usage => default;

    /// <summary>Tool results that differ from the recording, since the last <see cref="Clear"/>.</summary>
    public IReadOnlyList<string> Drift => _drift;

    public void BeginTurn() => Rounds = 0;

    public async Task<ModelTurn> SendAsync(string userMessage, CancellationToken ct)
    {
        if (_next >= cassette.Exchanges.Count)
            throw new InvalidOperationException($"cassette '{cassette.CaseId}' has {cassette.Exchanges.Count} exchange(s); the agent asked for more, so the agent's flow changed: record again");
        var exchange = cassette.Exchanges[_next++];
        // The first message is the eval question; a later one is the grounding retry prompt, which names the failed citations.
        if (exchange.UserMessage != userMessage) _drift.Add($"user message of exchange {_next}");
        _history += 2;
        Rounds = exchange.ToolCalls.Count + 1;

        foreach (var call in exchange.ToolCalls)
        {
            var result = await tools.DispatchAsync(call.Name, call.Input, ct);
            if (Cassette.HashResult(result) != call.ResultHash) _drift.Add(call.Name);
        }
        return new ModelTurn(exchange.Text, exchange.EndedNormally);
    }

    public void Truncate(int historyLength) => _history = Math.Min(_history, historyLength);

    public void Clear()
    {
        _next = 0;
        _history = 0;
        _drift.Clear();
    }
}
