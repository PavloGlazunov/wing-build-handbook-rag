using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using FpvBuildAdvisor.Core.Claude;

namespace FpvBuildAdvisor.Core.Agent;

public sealed record ToolCall(string Name, string InputJson)
{
    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The input for display: strict schemas make the model send every optional field, mostly as null, so null fields are dropped
    /// and non-ASCII text is written as is. Text that is not JSON comes back unchanged.
    /// </summary>
    public string CompactInput
    {
        get
        {
            try
            {
                return WithoutNulls(JsonNode.Parse(InputJson))?.ToJsonString(Readable) ?? InputJson;
            }
            catch (JsonException)
            {
                return InputJson;
            }
        }
    }

    private static JsonNode? WithoutNulls(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Where(p => p.Value is null).Select(p => p.Key).ToList()) obj.Remove(key);
                foreach (var (_, value) in obj) WithoutNulls(value);
                break;
            case JsonArray array:
                foreach (var item in array) WithoutNulls(item);
                break;
        }
        return node;
    }
}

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
    Action<ToolCall>? onToolCall = null)
{
    public const int MaxToolRounds = 12;

    private readonly List<BetaMessageParam> _history = [];
    private readonly IReadOnlyList<BetaToolUnion> _toolDefinitions = BuildTools();

    public static AdvisorAgent Create(AnthropicClient client, ClaudeOptions options, AdvisorTools tools, Action<ToolCall>? onToolCall = null) =>
        new(tools, options, (p, ct) => client.Beta.Messages.Create(p, ct), onToolCall);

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
        tools.ResetConversation();
        LastGrounding = null;
    }

    public async Task<string> AskAsync(string userMessage, CancellationToken ct)
    {
        tools.ResetSources();
        TurnUsage = default;
        var checkpoint = _history.Count;
        _history.Add(new BetaUserMessageParam { Content = userMessage });

        try
        {
            var answer = await RunTurnAsync(checkpoint, ct);
            LastGrounding = GroundingCheck.Check(answer, tools.RetrievedChunks, tools.ToolTexts);
            return answer;
        }
        catch
        {
            _history.RemoveRange(checkpoint, _history.Count - checkpoint);
            throw;
        }
    }

    private async Task<string> RunTurnAsync(int checkpoint, CancellationToken ct)
    {
        for (var round = 0; round < MaxToolRounds; round++)
        {
            var response = await send(BuildParams(), ct);
            LastUsage = response.Usage;
            TurnUsage += new TokenUsage(response.Usage.InputTokens, response.Usage.OutputTokens,
                response.Usage.CacheReadInputTokens ?? 0, response.Usage.CacheCreationInputTokens ?? 0);

            var (assistantBlocks, toolUses, text) = Split(response.Content);

            if (IsMaxTokens(response))
            {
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
                return $"{text}\n[request declined: {response.StopDetails.Explanation ?? response.StopDetails.Category?.ToString() ?? "refusal"}]".Trim();

            if (toolUses.Count == 0) return text;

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

        return "[stopped: too many tool rounds without a final answer]";
    }

    private MessageCreateParams BuildParams() => new()
    {
        Model = options.Model,
        MaxTokens = ClaudeDefaults.MaxTokens,
        Betas = [ClaudeDefaults.FallbackBeta],
        Fallbacks = new Default(),
        OutputConfig = new BetaOutputConfig { Effort = Effort.Medium },
        // Top-level breakpoint lands on the last message, so each tool round and each later turn reads the
        // history already sent from cache instead of paying for it again.
        CacheControl = new BetaCacheControlEphemeral(),
        System = new List<BetaTextBlockParam>
        {
            new() { Text = SystemPrompt.Text, CacheControl = new BetaCacheControlEphemeral() },
        },
        Tools = _toolDefinitions.ToList(),
        Messages = _history.ToList(),
    };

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
        foreach (var (definition, index) in ToolSchemas.All.Select((d, i) => (d, i)))
        {
            var raw = JsonDocument.Parse(definition.InputSchemaJson).RootElement.EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.Clone());
            var isLast = index == ToolSchemas.All.Count - 1;
            list.Add(new BetaTool
            {
                Name = definition.Name,
                Description = definition.Description,
                InputSchema = InputSchema.FromRawUnchecked(raw),
                Strict = true,
                // One breakpoint on the last tool caches system + tools as a unit.
                CacheControl = isLast ? new BetaCacheControlEphemeral() : null,
            });
        }
        return list;
    }
}
