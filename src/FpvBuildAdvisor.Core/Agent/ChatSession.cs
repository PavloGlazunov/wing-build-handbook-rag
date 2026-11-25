using System.Diagnostics;
using Anthropic.Models.Beta.Messages;
using FpvBuildAdvisor.Core.Claude;

namespace FpvBuildAdvisor.Core.Agent;

public enum ChatRole { User, Assistant, Error }

/// <summary>One line of the conversation as a UI shows it; the assistant entry carries what the turn did.</summary>
public sealed record ChatEntry(
    ChatRole Role,
    string Text,
    IReadOnlyList<ToolCall> ToolCalls,
    IReadOnlyList<SourceRef> Sources,
    GroundingReport? Grounding,
    TokenUsage Usage,
    TimeSpan Elapsed,
    decimal? Cost)
{
    public static ChatEntry Simple(ChatRole role, string text) =>
        new(role, text, [], [], null, default, TimeSpan.Zero, null);
}

/// <summary>
/// A conversation as a UI sees it: the entries, the tool calls of the turn in progress, and a <see cref="Changed"/> event so a
/// page can redraw while Claude is still working. One session per browser circuit (it owns the scoped
/// <see cref="AdvisorTools"/> and the agent history); the UI thread only reads snapshots, the turn runs on its own task.
/// </summary>
public sealed class ChatSession
{
    private readonly object _gate = new();
    private readonly List<ChatEntry> _entries = [];
    private readonly List<ToolCall> _pending = [];
    private readonly AdvisorTools _tools;
    private readonly ClaudeOptions _options;
    private readonly AdvisorAgent _agent;

    public ChatSession(AdvisorTools tools, ClaudeOptions options, Func<MessageCreateParams, CancellationToken, Task<BetaMessage>> send)
    {
        _tools = tools;
        _options = options;
        _agent = new AdvisorAgent(tools, options, send, OnToolCall);
    }

    public event Action? Changed;

    public bool Busy { get; private set; }

    public IReadOnlyList<ChatEntry> Entries { get { lock (_gate) return _entries.ToArray(); } }

    /// <summary>Tool calls Claude has made in the turn that is still running.</summary>
    public IReadOnlyList<ToolCall> PendingToolCalls { get { lock (_gate) return _pending.ToArray(); } }

    public async Task AskAsync(string question, CancellationToken ct)
    {
        question = question.Trim();
        if (question.Length == 0) return;
        lock (_gate)
        {
            if (Busy) return;
            Busy = true;
            _pending.Clear();
            _entries.Add(ChatEntry.Simple(ChatRole.User, question));
        }
        Changed?.Invoke();

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var answer = await _agent.AskAsync(question, ct);
            stopwatch.Stop();
            var usage = _agent.TurnUsage;
            Add(new ChatEntry(ChatRole.Assistant, answer, PendingToolCalls, _tools.LastSources.Distinct().ToList(),
                _agent.LastGrounding, usage, stopwatch.Elapsed, usage.Cost(_options.Pricing)));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Add(ChatEntry.Simple(ChatRole.Error, e.Message));
        }
        finally
        {
            lock (_gate)
            {
                Busy = false;
                _pending.Clear();
            }
            Changed?.Invoke();
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _entries.Clear();
            _pending.Clear();
        }
        _agent.Reset();
        Changed?.Invoke();
    }

    private void Add(ChatEntry entry)
    {
        lock (_gate) _entries.Add(entry);
    }

    private void OnToolCall(ToolCall call)
    {
        lock (_gate) _pending.Add(call);
        Changed?.Invoke();
    }
}
