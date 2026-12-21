using System.Text.Json;
using WingBuildHandbook.Core.Agent;

namespace WingBuildHandbook.Core.Eval;

/// <summary>
/// Passes everything to the real conversation and writes down each exchange: the tool calls that ran during it (read from
/// <see cref="AdvisorTools.Invocations"/>) and the answer. <see cref="Clear"/> starts a new case.
/// </summary>
public sealed class RecordingConversation : IModelConversation
{
    private readonly IModelConversation _inner;
    private readonly AdvisorTools _tools;
    private readonly List<CassetteExchange> _exchanges = [];

    public RecordingConversation(IModelConversation inner, AdvisorTools tools)
    {
        _inner = inner;
        _tools = tools;
        // The tools keep their call trace only for a recorder; a chat or web session does not pay for it.
        tools.TraceInvocations = true;
    }

    public IReadOnlyList<CassetteExchange> Exchanges => _exchanges;

    public int HistoryLength => _inner.HistoryLength;

    public int Rounds => _inner.Rounds;

    public Usage.TokenUsage Usage => _inner.Usage;

    public void BeginTurn() => _inner.BeginTurn();

    public async Task<ModelTurn> SendAsync(string userMessage, CancellationToken ct)
    {
        var from = _tools.Invocations.Count;
        var turn = await _inner.SendAsync(userMessage, ct);
        var calls = _tools.Invocations.Skip(from)
            .Select(i => new RecordedToolCall(i.Name, JsonDocument.Parse(i.InputJson).RootElement.Clone(), Cassette.HashResult(i.Result)))
            .ToList();
        _exchanges.Add(new CassetteExchange(userMessage, calls, turn.Text, turn.EndedNormally));
        return turn;
    }

    public void Truncate(int historyLength) => _inner.Truncate(historyLength);

    public void Clear()
    {
        _exchanges.Clear();
        _inner.Clear();
    }

    public Cassette ToCassette(string caseId, string question, string model, DateTimeOffset recordedAt) =>
        new(caseId, question, model, recordedAt, _exchanges.ToList());
}
