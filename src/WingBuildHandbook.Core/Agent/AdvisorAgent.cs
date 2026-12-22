using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Core.Agent;

/// <summary>
/// What is done with an answer, independent of the model provider: the grounding check, one retry when the answer cites a page no search
/// returned, and taking a failed turn back out of the history so the conversation always stays in a state the API accepts.
/// The loop itself (history, tool rounds, provider messages) is behind <see cref="IModelConversation"/>.
/// </summary>
/// <param name="onRetry">Called before the answer is written again because it cited a page no search returned; what streamed so far is void.</param>
public sealed class AdvisorAgent(AdvisorTools tools, IModelConversation model, ILogger? logger = null, Action? onRetry = null)
{
    private readonly ILogger _log = logger ?? NullLogger.Instance;
    private readonly List<string> _userTexts = [];

    /// <summary>Tokens of every API round of the last turn; a turn with tool calls makes several requests.</summary>
    public TokenUsage TurnUsage => model.Usage;

    /// <summary>Citations and pad names in the last answer that no retrieved chunk backs up.</summary>
    public GroundingReport? LastGrounding { get; private set; }

    public int HistoryLength => model.HistoryLength;

    public void Reset()
    {
        model.Clear();
        _userTexts.Clear();
        tools.ResetConversation();
        LastGrounding = null;
    }

    public async Task<string> AskAsync(string userMessage, CancellationToken ct)
    {
        tools.ResetSources();
        model.BeginTurn();
        var checkpoint = model.HistoryLength;
        _userTexts.Add(userMessage);
        var stopwatch = Stopwatch.StartNew();
        using var span = Telemetry.StartAgentTurn();

        try
        {
            var turn = await model.SendAsync(userMessage, ct);
            var answer = turn.Text;
            LastGrounding = Ground(answer);
            if (turn.EndedNormally && LastGrounding.UnresolvedCitations.Count > 0) answer = await RetryAsync(answer, ct);
            var usage = model.Usage;
            span.RecordUsage(usage)?
                .SetTag("fpv.turn.rounds", model.Rounds)
                .SetTag("fpv.turn.ended_normally", turn.EndedNormally)
                .SetTag("fpv.grounding.unresolved_citations", LastGrounding.UnresolvedCitations.Count)
                .SetTag("fpv.grounding.unsupported_tokens", LastGrounding.UnsupportedTokens.Count);
            _log.LogInformation(
                "Turn finished: {Rounds} rounds, {ElapsedMs} ms, tokens in {Input} / out {Output} / cache read {CacheRead} / cache write {CacheWrite}, {Ungrounded} ungrounded",
                model.Rounds, stopwatch.ElapsedMilliseconds, usage.Input, usage.Output, usage.CacheRead, usage.CacheWrite,
                LastGrounding.UnresolvedCitations.Count + LastGrounding.UnsupportedTokens.Count);
            return answer;
        }
        catch (Exception e)
        {
            model.Truncate(checkpoint);
            _userTexts.RemoveAt(_userTexts.Count - 1);
            if (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                span.Fail(e);
                _log.LogWarning(e, "Turn failed after {Rounds} rounds and {ElapsedMs} ms; rolled back", model.Rounds, stopwatch.ElapsedMilliseconds);
            }
            throw;
        }
    }

    private GroundingReport Ground(string answer) =>
        GroundingCheck.Check(answer, tools.RetrievedChunks, tools.ToolTexts, tools.ToolResults.Concat(_userTexts).ToList());

    /// <summary>
    /// One more round trip when the answer cites a page no search returned: the model is told which citations failed and may search
    /// again or drop the claim. The new answer replaces the first only if it ended normally and has fewer unresolved citations;
    /// otherwise the history goes back to the first answer. Pads, numbers and ids are not retried: they are flagged more often by chance.
    /// </summary>
    private async Task<string> RetryAsync(string answer, CancellationToken ct)
    {
        var first = LastGrounding!;
        var mark = model.HistoryLength;
        _log.LogInformation("Retrying once: unresolved citations {Citations}", string.Join(", ", first.UnresolvedCitations));
        Activity.Current?.SetTag("fpv.turn.retried", true);
        onRetry?.Invoke();
        var prompt = $"Before you finish: {string.Join(", ", first.UnresolvedCitations)} does not match any page that search_docs returned in this " +
            "conversation. Answer again. Cite only sources and pages the tools returned, search again if you need to, and drop a claim you cannot back.";
        try
        {
            var retried = await model.SendAsync(prompt, ct);
            var report = Ground(retried.Text);
            if (retried.EndedNormally && report.UnresolvedCitations.Count < first.UnresolvedCitations.Count)
            {
                LastGrounding = report;
                return retried.Text;
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _log.LogWarning(e, "Retry failed; keeping the first answer");
        }
        model.Truncate(mark);
        return answer;
    }
}
