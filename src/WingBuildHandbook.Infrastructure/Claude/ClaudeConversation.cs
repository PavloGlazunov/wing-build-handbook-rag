using System.Diagnostics;
using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Infrastructure.Claude;

/// <summary>
/// Manual Claude tool loop over <see cref="AdvisorTools"/>: send history + tools, execute every tool_use block,
/// return all tool_results in one user message, repeat until the model stops. The system prompt and the tool list
/// carry cache_control so the stable prefix is served from the prompt cache, and a top-level cache_control caches
/// the growing conversation. A turn that is cut off mid tool call is dropped so the history always stays in a state the API accepts.
/// What to do with the answer (grounding, retry, rollback of a failed turn) is <see cref="AdvisorAgent"/>'s business, not this class's.
/// </summary>
public sealed class ClaudeConversation(
    AdvisorTools tools,
    ClaudeOptions options,
    Func<MessageCreateParams, CancellationToken, Task<BetaMessage>> send,
    Action<ToolCall>? onToolCall = null,
    ILogger? logger = null) : IModelConversation
{
    public const int MaxToolRounds = 12;

    private readonly List<BetaMessageParam> _history = [];
    private readonly IReadOnlyList<BetaToolUnion> _toolDefinitions = BuildTools();
    private readonly ILogger _log = logger ?? NullLogger.Instance;

    public int HistoryLength => _history.Count;

    public int Rounds { get; private set; }

    public TokenUsage Usage { get; private set; }

    public void BeginTurn()
    {
        Usage = default;
        Rounds = 0;
    }

    public void Truncate(int historyLength)
    {
        if (historyLength < _history.Count) _history.RemoveRange(historyLength, _history.Count - historyLength);
    }

    public void Clear() => _history.Clear();

    public Task<ModelTurn> SendAsync(string userMessage, CancellationToken ct)
    {
        var checkpoint = _history.Count;
        _history.Add(new BetaUserMessageParam { Content = userMessage });
        return RunTurnAsync(checkpoint, ct);
    }

    private async Task<ModelTurn> RunTurnAsync(int checkpoint, CancellationToken ct)
    {
        for (var round = 0; round < MaxToolRounds; round++)
        {
            var stopwatch = Stopwatch.StartNew();
            Rounds = round + 1;
            var response = await RequestAsync(ct);

            var (assistantBlocks, toolUses, text) = Split(response.Content);
            _log.LogDebug(
                "Round {Round}: stop {StopReason}, {ToolUses} tool calls, {ElapsedMs} ms, tokens in {Input} / out {Output} / cache read {CacheRead} / cache write {CacheWrite}",
                Rounds, response.StopReason?.ToString().Trim('"') ?? "none", toolUses.Count, stopwatch.ElapsedMilliseconds,
                response.Usage.InputTokens, response.Usage.OutputTokens, response.Usage.CacheReadInputTokens ?? 0, response.Usage.CacheCreationInputTokens ?? 0);

            if (IsMaxTokens(response))
            {
                _log.LogWarning("Round {Round} hit max_tokens ({MaxTokens}){Detail}", Rounds, ClaudeDefaults.MaxTokens,
                    toolUses.Count > 0 ? " while calling tools; turn dropped" : "");
                if (toolUses.Count > 0)
                {
                    // Tool calls were cut off; nothing can be executed. Drop the turn so the history stays valid.
                    Truncate(checkpoint);
                    return new ModelTurn($"{text}\n[truncated: max_tokens reached while calling tools; try a narrower question]".Trim(), false);
                }
                _history.Add(new BetaAssistantMessageParam { Content = assistantBlocks });
                return new ModelTurn($"{text}\n[truncated: max_tokens reached]".Trim(), false);
            }

            _history.Add(new BetaAssistantMessageParam { Content = assistantBlocks });

            if (response.StopDetails is not null)
            {
                _log.LogWarning("Request declined in round {Round}: {Category}", Rounds, response.StopDetails.Category?.ToString().Trim('"') ?? "refusal");
                return new ModelTurn($"{text}\n[request declined: {response.StopDetails.Explanation ?? response.StopDetails.Category?.ToString() ?? "refusal"}]".Trim(), false);
            }

            if (toolUses.Count == 0) return new ModelTurn(text, true);

            List<BetaContentBlockParam> results = [];
            foreach (var toolUse in toolUses)
            {
                var inputJson = JsonSerializer.Serialize(toolUse.Input);
                onToolCall?.Invoke(new ToolCall(toolUse.Name, inputJson));
                var result = await tools.DispatchAsync(toolUse.Name, JsonElement.Parse(inputJson), ct);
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
        return new ModelTurn("[stopped: too many tool rounds without a final answer]", false);
    }

    /// <summary>One request to the model, as a <c>chat</c> span of its own that ends before the tool calls it asked for start.</summary>
    private async Task<BetaMessage> RequestAsync(CancellationToken ct)
    {
        var provider = options.Provider.GenAiName();
        using var span = Telemetry.StartChat(provider, options.Model);
        var started = Stopwatch.GetTimestamp();
        Exception? failure = null;
        try
        {
            var response = await send(BuildParams(), ct);
            var round = new TokenUsage(response.Usage.InputTokens, response.Usage.OutputTokens,
                response.Usage.CacheReadInputTokens ?? 0, response.Usage.CacheCreationInputTokens ?? 0);
            Usage += round;
            Telemetry.RecordTokens(provider, options.Model, round);
            span.RecordUsage(round)?.SetTag("gen_ai.response.finish_reasons", new[] { response.StopReason?.ToString().Trim('"') ?? "none" });
            return response;
        }
        catch (Exception e)
        {
            failure = e; // the metric tags a cancelled request too, so it never counts as a success
            if (e is not OperationCanceledException || !ct.IsCancellationRequested)
                span.Fail(e); // an HTTP timeout is a TaskCanceledException too; only the caller's own cancel is not a failure
            throw;
        }
        finally
        {
            Telemetry.RecordOperation("chat", provider, options.Model, Stopwatch.GetElapsedTime(started), failure);
        }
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
        List<BetaContentBlockParam> blocks = [];
        List<BetaToolUseBlock> toolUses = [];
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
        List<BetaToolUnion> list = [];
        foreach (var definition in ToolSchemas.All)
        {
            var raw = JsonElement.Parse(definition.InputSchemaJson).EnumerateObject()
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
