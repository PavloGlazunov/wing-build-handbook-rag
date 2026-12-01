using System.Diagnostics;
using Anthropic.Models.Beta.Messages;
using FpvBuildAdvisor.Core;
using FpvBuildAdvisor.Core.Agent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FpvBuildAdvisor.Infrastructure.Claude;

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
    private readonly ILogger _log;
    private readonly System.Text.StringBuilder _text = new();
    private long _lastTextChange;

    /// <summary>Redraws while text streams in at most this often; a repaint per token would only burn the circuit.</summary>
    private static readonly long TextRedrawTicks = Stopwatch.Frequency / 12;

    public ChatSession(
        AdvisorTools tools, ClaudeOptions options, Func<MessageCreateParams, CancellationToken, Task<BetaMessage>> send, ILogger? logger = null)
    {
        _tools = tools;
        _options = options;
        _log = logger ?? NullLogger.Instance;
        _agent = new AdvisorAgent(tools, options, send, OnToolCall, logger);
    }

    /// <summary>
    /// A session whose answers stream: the delegate gets a callback and calls it with each piece of text while the model
    /// writes, see <see cref="PendingText"/>.
    /// </summary>
    public ChatSession(
        AdvisorTools tools, ClaudeOptions options, Func<MessageCreateParams, Action<string>, CancellationToken, Task<BetaMessage>> send, ILogger? logger = null)
    {
        _tools = tools;
        _options = options;
        _log = logger ?? NullLogger.Instance;
        _agent = new AdvisorAgent(tools, options, (request, ct) => send(request, OnText, ct), OnToolCall, logger);
    }

    public event Action? Changed;

    public bool Busy { get; private set; }

    public IReadOnlyList<ChatEntry> Entries { get { lock (_gate) return _entries.ToArray(); } }

    /// <summary>Tool calls Claude has made in the turn that is still running.</summary>
    public IReadOnlyList<ToolCall> PendingToolCalls { get { lock (_gate) return _pending.ToArray(); } }

    /// <summary>Text of the answer written so far in the turn that is still running; cleared when the model moves on to a tool call.</summary>
    public string PendingText { get { lock (_gate) return _text.ToString(); } }

    public async Task AskAsync(string question, CancellationToken ct)
    {
        question = question.Trim();
        if (question.Length == 0) return;
        lock (_gate)
        {
            if (Busy) return;
            Busy = true;
            _pending.Clear();
            _text.Clear();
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
            _log.LogError(e, "Turn failed");
            Add(ChatEntry.Simple(ChatRole.Error, UserMessage(e)));
        }
        finally
        {
            lock (_gate)
            {
                Busy = false;
                _pending.Clear();
                _text.Clear();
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
            _text.Clear();
        }
        _agent.Reset();
        Changed?.Invoke();
    }

    private void Add(ChatEntry entry)
    {
        lock (_gate) _entries.Add(entry);
    }

    /// <summary>
    /// What the person sees of a failure. A missing setting (<see cref="AdvisorConfigurationException"/>, whose message
    /// says what to set) is shown as it is; an HTTP failure shows its status; any other message may carry a provider's
    /// response body, so it stays in the log.
    /// </summary>
    public static string UserMessage(Exception e) => e switch
    {
        AdvisorConfigurationException => e.Message,
        HttpRequestException { StatusCode: { } status } => $"The request failed (HTTP {(int)status} {status}). Details are in the server log.",
        _ => $"The request failed ({e.GetType().Name}). Details are in the server log.",
    };

    private void OnToolCall(ToolCall call)
    {
        lock (_gate)
        {
            _pending.Add(call);
            // The text so far was the lead-in to this call; the answer is what comes after the tool results.
            _text.Clear();
        }
        Changed?.Invoke();
    }

    private void OnText(string piece)
    {
        bool redraw;
        lock (_gate)
        {
            _text.Append(piece);
            var now = Stopwatch.GetTimestamp();
            redraw = now - _lastTextChange >= TextRedrawTicks;
            if (redraw) _lastTextChange = now;
        }
        if (redraw) Changed?.Invoke();
    }
}
