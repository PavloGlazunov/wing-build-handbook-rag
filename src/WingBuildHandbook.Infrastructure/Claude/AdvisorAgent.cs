using System.Diagnostics;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Infrastructure.Claude;

/// <summary>
/// Manual Claude tool loop over <see cref="AdvisorTools"/>: send history + tools, execute every tool_use block,
/// return all tool_results in one user message, repeat until the model stops. The system prompt and the tool list
/// carry cache_control so the stable prefix is served from the prompt cache, and a top-level cache_control caches
/// the growing conversation. A turn that fails (API error, max_tokens
/// mid tool call) is rolled back so the conversation always stays in a state the API accepts.
/// </summary>
public sealed class AdvisorAgent(
    AdvisorTools tools,
    ClaudeOptions options,
    Func<MessageCreateParams, CancellationToken, Task<BetaMessage>> send,
    Action<ToolCall>? onToolCall = null,
    ILogger? logger = null,
    Action? onRetry = null)
{
    public const int MaxToolRounds = 12;

    private readonly List<BetaMessageParam> _history = [];
    private readonly IReadOnlyList<BetaToolUnion> _toolDefinitions = BuildTools();
    private readonly ILogger _log = logger ?? NullLogger.Instance;
    private readonly List<string> _userTexts = [];
    private int _rounds;
    private bool _endedNormally;

    /// <param name="onText">Receives the answer's text while it is written; without it the request is not streamed.</param>
    /// <param name="onRetry">Called before the answer is written again because it cited a page no search returned; what <paramref name="onText"/> got so far is void.</param>
    public static AdvisorAgent Create(
        AnthropicClient client, ClaudeOptions options, AdvisorTools tools, Action<ToolCall>? onToolCall = null, ILogger? logger = null,
        Action<string>? onText = null, Action? onRetry = null) =>
        new(tools, options, (p, ct) => ClaudeStreaming.SendAsync(client, p, onText, ct), onToolCall, logger, onRetry);

    /// <summary>Usage of the last API response (cache_read_input_tokens verifies caching).</summary>
    public BetaUsage? LastUsage { get; private set; }

    /// <summary>Tokens of every API round of the last turn; a turn with tool calls makes several requests.</summary>
    public TokenUsage TurnUsage { get; private set; }

    /// <summary>Citations and pad names in the last answer that no retrieved chunk backs up.</summary>
    public GroundingReport? LastGrounding { get; private set; }

    public int HistoryLength => _history.Count;

    public void Reset()
    {
        _history.Clear();
        _userTexts.Clear();
        tools.ResetConversation();
        LastGrounding = null;
    }

    public async Task<string> AskAsync(string userMessage, CancellationToken ct)
    {
        tools.ResetSources();
        TurnUsage = default;
        _rounds = 0;
        var checkpoint = _history.Count;
        _history.Add(new BetaUserMessageParam { Content = userMessage });
        _userTexts.Add(userMessage);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var answer = await RunTurnAsync(checkpoint, ct);
            LastGrounding = Ground(answer);
            if (_endedNormally && LastGrounding.UnresolvedCitations.Count > 0) answer = await RetryAsync(answer, ct);
            _log.LogInformation(
                "Turn finished: {Rounds} rounds, {ElapsedMs} ms, tokens in {Input} / out {Output} / cache read {CacheRead} / cache write {CacheWrite}, {Ungrounded} ungrounded",
                _rounds, stopwatch.ElapsedMilliseconds, TurnUsage.Input, TurnUsage.Output, TurnUsage.CacheRead, TurnUsage.CacheWrite,
                LastGrounding.UnresolvedCitations.Count + LastGrounding.UnsupportedTokens.Count);
            return answer;
        }
        catch (Exception e)
        {
            _history.RemoveRange(checkpoint, _history.Count - checkpoint);
            _userTexts.RemoveAt(_userTexts.Count - 1);
            if (e is not OperationCanceledException)
                _log.LogWarning(e, "Turn failed after {Rounds} rounds and {ElapsedMs} ms; rolled back", _rounds, stopwatch.ElapsedMilliseconds);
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
        var mark = _history.Count;
        _log.LogInformation("Retrying once: unresolved citations {Citations}", string.Join(", ", first.UnresolvedCitations));
        onRetry?.Invoke();
        _history.Add(new BetaUserMessageParam
        {
            Content = $"Before you finish: {string.Join(", ", first.UnresolvedCitations)} does not match any page that search_docs returned in this " +
                "conversation. Answer again. Cite only sources and pages the tools returned, search again if you need to, and drop a claim you cannot back.",
        });
        try
        {
            var retried = await RunTurnAsync(mark, ct);
            var report = Ground(retried);
            if (_endedNormally && report.UnresolvedCitations.Count < first.UnresolvedCitations.Count)
            {
                LastGrounding = report;
                return retried;
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _log.LogWarning(e, "Retry failed; keeping the first answer");
        }
        _history.RemoveRange(mark, _history.Count - mark);
        return answer;
    }

    private async Task<string> RunTurnAsync(int checkpoint, CancellationToken ct)
    {
        _endedNormally = false;
        for (var round = 0; round < MaxToolRounds; round++)
        {
            var stopwatch = Stopwatch.StartNew();
            _rounds = round + 1;
            var response = await send(BuildParams(), ct);
            LastUsage = response.Usage;
            TurnUsage += new TokenUsage(response.Usage.InputTokens, response.Usage.OutputTokens,
                response.Usage.CacheReadInputTokens ?? 0, response.Usage.CacheCreationInputTokens ?? 0);

            var (assistantBlocks, toolUses, text) = Split(response.Content);
            _log.LogDebug(
                "Round {Round}: stop {StopReason}, {ToolUses} tool calls, {ElapsedMs} ms, tokens in {Input} / out {Output} / cache read {CacheRead} / cache write {CacheWrite}",
                _rounds, response.StopReason?.ToString().Trim('"') ?? "none", toolUses.Count, stopwatch.ElapsedMilliseconds,
                response.Usage.InputTokens, response.Usage.OutputTokens, response.Usage.CacheReadInputTokens ?? 0, response.Usage.CacheCreationInputTokens ?? 0);

            if (IsMaxTokens(response))
            {
                _log.LogWarning("Round {Round} hit max_tokens ({MaxTokens}){Detail}", _rounds, ClaudeDefaults.MaxTokens,
                    toolUses.Count > 0 ? " while calling tools; turn dropped" : "");
                if (toolUses.Count > 0)
                {
                    // Tool calls were cut off; nothing can be executed. Drop the turn so the history stays valid.
                    _history.RemoveRange(checkpoint, _history.Count - checkpoint);
                    return $"{text}\n[truncated: max_tokens reached while calling tools; try a narrower question]".Trim();
                }
                _history.Add(new BetaAssistantMessageParam { Content = assistantBlocks });
                return $"{text}\n[truncated: max_tokens reached]".Trim();
            }

            _history.Add(new BetaAssistantMessageParam { Content = assistantBlocks });

            if (response.StopDetails is not null)
            {
                _log.LogWarning("Request declined in round {Round}: {Category}", _rounds, response.StopDetails.Category?.ToString().Trim('"') ?? "refusal");
                return $"{text}\n[request declined: {response.StopDetails.Explanation ?? response.StopDetails.Category?.ToString() ?? "refusal"}]".Trim();
            }

            if (toolUses.Count == 0)
            {
                _endedNormally = true;
                return text;
            }

            var results = new List<BetaContentBlockParam>();
            foreach (var toolUse in toolUses)
            {
                var inputJson = JsonSerializer.Serialize(toolUse.Input);
                onToolCall?.Invoke(new ToolCall(toolUse.Name, inputJson));
                var result = await tools.DispatchAsync(toolUse.Name, JsonDocument.Parse(inputJson).RootElement, ct);
                results.Add(new BetaToolResultBlockParam
                {
                    ToolUseID = toolUse.ID,
                    Content = result,
                    IsError = AdvisorTools.IsErrorResult(result),
                });
            }
            _history.Add(new BetaUserMessageParam { Content = results });
        }

        _log.LogWarning("Stopped after {MaxRounds} tool rounds without a final answer", MaxToolRounds);
        return "[stopped: too many tool rounds without a final answer]";
    }

    private MessageCreateParams BuildParams() => ClaudeDefaults.WithServerFallback(new()
    {
        Model = options.Model,
        MaxTokens = ClaudeDefaults.MaxTokens,
        OutputConfig = new BetaOutputConfig { Effort = options.ChatEffort },
        // Top-level breakpoint lands on the last message, so each tool round and each later turn reads the
        // history already sent from cache instead of paying for it again.
        CacheControl = new BetaCacheControlEphemeral { Ttl = options.CacheTtl },
        System = new List<BetaTextBlockParam>
        {
            // One breakpoint here caches tools and system together; it carries the same lifetime as the history, since a
            // longer entry may not come after a shorter one.
            new() { Text = SystemPrompt.Text, CacheControl = new BetaCacheControlEphemeral { Ttl = options.CacheTtl } },
        },
        Tools = _toolDefinitions.ToList(),
        Messages = _history.ToList(),
    }, options);

    private static (List<BetaContentBlockParam> Blocks, List<BetaToolUseBlock> ToolUses, string Text) Split(IReadOnlyList<BetaContentBlock> content)
    {
        var blocks = new List<BetaContentBlockParam>();
        var toolUses = new List<BetaToolUseBlock>();
        var text = new System.Text.StringBuilder();

        foreach (var block in content)
        {
            if (block.TryPickText(out var t))
            {
                blocks.Add(new BetaTextBlockParam { Text = t.Text });
                text.Append(t.Text);
            }
            else if (block.TryPickThinking(out var thinking))
            {
                // Signature must round-trip unchanged (preserved thinking).
                blocks.Add(new BetaThinkingBlockParam { Thinking = thinking.Thinking, Signature = thinking.Signature });
            }
            else if (block.TryPickRedactedThinking(out var redacted))
            {
                blocks.Add(new BetaRedactedThinkingBlockParam { Data = redacted.Data });
            }
            else if (block.TryPickFallback(out var fallback))
            {
                // Marks where a fallback model took over; the API wants it back in its original position.
                // The trigger is accepted and ignored by the server, so it is not echoed.
                blocks.Add(new BetaFallbackBlockParam
                {
                    From = new BetaFallbackInfoParam { Model = fallback.From.Model },
                    To = new BetaFallbackInfoParam { Model = fallback.To.Model },
                });
            }
            else if (block.TryPickToolUse(out var toolUse))
            {
                blocks.Add(new BetaToolUseBlockParam { ID = toolUse.ID, Name = toolUse.Name, Input = toolUse.Input });
                toolUses.Add(toolUse);
            }
        }
        return (blocks, toolUses, text.ToString().Trim());
    }

    private static bool IsMaxTokens(BetaMessage response) =>
        response.StopReason is { } reason && reason == BetaStopReason.MaxTokens;

    private static List<BetaToolUnion> BuildTools()
    {
        var list = new List<BetaToolUnion>();
        foreach (var definition in ToolSchemas.All)
        {
            var raw = JsonDocument.Parse(definition.InputSchemaJson).RootElement.EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.Clone());
            // No breakpoint here: the one on the system block already caches the tools in front of it.
            list.Add(new BetaTool
            {
                Name = definition.Name,
                Description = definition.Description,
                InputSchema = InputSchema.FromRawUnchecked(raw),
                Strict = true,
            });
        }
        return list;
    }
}
