using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Chat.Ollama;

/// <summary>
/// The advisor's tool loop on a local model (<c>POST /api/chat</c>, no streaming): the same seven tools and system prompt as the Claude
/// conversation, so the loop, <see cref="AdvisorAgent"/>'s grounding and retry, the rollback and the eval run without an API key.
/// A small model answers worse and calls tools less reliably; this is for exercising the plumbing, not for judging answer quality.
/// </summary>
public sealed partial class OllamaConversation : IModelConversation
{
    public const int MaxToolRounds = 12;

    /// <summary>A prompt this share of the window or more is treated as cut off.</summary>
    private const double ContextFullShare = 0.95;

    private readonly AdvisorTools _tools;
    private readonly OllamaChatOptions _options;
    private readonly Func<HttpClient> _http;
    private readonly Action<ToolCall>? _onToolCall;
    private readonly ILogger _log;
    private readonly Uri _endpoint;
    private readonly JsonArray _toolDefinitions = BuildTools();
    private readonly List<JsonNode> _history = [];

    public OllamaConversation(
        AdvisorTools tools, OllamaChatOptions options, Func<HttpClient> http, Action<ToolCall>? onToolCall = null, ILogger? logger = null)
    {
        // "localhost:11434" parses as an absolute URI with the scheme "localhost", so the scheme is checked too.
        if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var baseUri) || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            throw new AdvisorConfigurationException($"OllamaChat:Endpoint '{options.Endpoint}' is not an http(s) URL (default http://localhost:11434).");

        _tools = tools;
        _options = options;
        _http = http;
        _onToolCall = onToolCall;
        _log = logger ?? NullLogger.Instance;
        _endpoint = new Uri(baseUri, "/api/chat");
    }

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

    public async Task<ModelTurn> SendAsync(string userMessage, CancellationToken ct)
    {
        var checkpoint = _history.Count;
        _history.Add(new JsonObject { ["role"] = "user", ["content"] = userMessage });

        for (var round = 0; round < MaxToolRounds; round++)
        {
            var stopwatch = Stopwatch.StartNew();
            Rounds = round + 1;
            using var doc = await ChatAsync(ct);
            var root = doc.RootElement;
            var message = root.GetProperty("message");
            var promptTokens = Count(root, "prompt_eval_count");
            Usage += new TokenUsage(promptTokens, Count(root, "eval_count"), 0, 0);

            // Ollama cuts a prompt that does not fit num_ctx from the front, and still says done_reason "stop": the system prompt and
            // the tool schemas go first, so the answer would be written without them. A prompt that fills the window is taken as cut.
            if (promptTokens >= _options.NumCtx * ContextFullShare)
            {
                _log.LogWarning("Round {Round}: the prompt is {Tokens} tokens of OllamaChat:NumCtx {NumCtx}; the server may have cut it", Rounds, promptTokens, _options.NumCtx);
                Truncate(checkpoint);
                return new ModelTurn($"[context full: the conversation takes {promptTokens} of {_options.NumCtx} tokens, so Ollama would drop the start of it; raise OllamaChat:NumCtx or use /reset]", false);
            }

            var text = Think().Replace(message.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "", "").Trim();
            var calls = ToolCalls(message);
            var reason = root.TryGetProperty("done_reason", out var r) ? r.GetString() : null;
            _log.LogDebug("Round {Round}: done_reason {Reason}, {ToolUses} tool calls, {ElapsedMs} ms", Rounds, reason ?? "none", calls.Count, stopwatch.ElapsedMilliseconds);

            if (reason == "length")
            {
                _log.LogWarning("Round {Round} hit the context or output limit{Detail}", Rounds, calls.Count > 0 ? " while calling tools; turn dropped" : "");
                if (calls.Count > 0)
                {
                    Truncate(checkpoint);
                    return new ModelTurn($"{text}\n[truncated: output limit reached while calling tools; try a narrower question]".Trim(), false);
                }
                _history.Add(AssistantMessage(text, []));
                return new ModelTurn($"{text}\n[truncated: output limit reached]".Trim(), false);
            }

            if (calls.Count == 0 && text.Length == 0)
            {
                // Nothing to show and nothing to keep: an empty assistant message would only teach the model to answer with nothing.
                _log.LogWarning("Round {Round}: the model answered with no text and no tool call", Rounds);
                Truncate(checkpoint);
                return new ModelTurn("[empty answer from the model]", false);
            }

            _history.Add(AssistantMessage(text, calls));
            if (calls.Count == 0) return new ModelTurn(text, true);

            foreach (var call in calls)
            {
                var inputJson = call.Arguments.ToJsonString();
                _onToolCall?.Invoke(new ToolCall(call.Name, inputJson));
                var result = await _tools.DispatchAsync(call.Name, JsonElement.Parse(inputJson), ct);
                _history.Add(new JsonObject { ["role"] = "tool", ["tool_name"] = call.Name, ["content"] = result });
            }
        }

        _log.LogWarning("Stopped after {MaxRounds} tool rounds without a final answer", MaxToolRounds);
        return new ModelTurn("[stopped: too many tool rounds without a final answer]", false);
    }

    private async Task<JsonDocument> ChatAsync(CancellationToken ct)
    {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = SystemPrompt.Text } };
        foreach (var message in _history) messages.Add(message.DeepClone());

        var body = new JsonObject
        {
            ["model"] = _options.Model,
            ["stream"] = false,
            ["messages"] = messages,
            ["tools"] = _toolDefinitions.DeepClone(),
            ["options"] = new JsonObject { ["num_ctx"] = _options.NumCtx, ["temperature"] = _options.Temperature },
        };
        if (_options.Think is { } think) body["think"] = think;

        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var span = Telemetry.StartChat("ollama", _options.Model);
        var started = Stopwatch.GetTimestamp();
        Exception? failure = null;
        try
        {
            using var response = await _http().SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var hint = response.StatusCode == HttpStatusCode.NotFound
                    ? $" Is the model pulled? Run .\\podman\\ollama.ps1 -Model {_options.Model} (or: ollama pull {_options.Model})."
                    : "";
                throw new HttpRequestException($"Ollama chat failed ({(int)response.StatusCode}): {json}.{hint}", null, response.StatusCode);
            }
            var doc = JsonDocument.Parse(json);
            var usage = new TokenUsage(Count(doc.RootElement, "prompt_eval_count"), Count(doc.RootElement, "eval_count"), 0, 0);
            Telemetry.RecordTokens("ollama", _options.Model, usage);
            span.RecordUsage(usage)?
                .SetTag("gen_ai.response.finish_reasons", new[] { doc.RootElement.TryGetProperty("done_reason", out var r) ? r.GetString() ?? "none" : "none" });
            return doc;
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
            Telemetry.RecordOperation("chat", "ollama", _options.Model, Stopwatch.GetElapsedTime(started), failure);
        }
    }

    private static long Count(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    private readonly record struct Call(string Name, JsonObject Arguments);

    /// <summary>The model's tool calls; arguments come as an object, though some models send them as a JSON string, and a model may send none.</summary>
    private static List<Call> ToolCalls(JsonElement message)
    {
        List<Call> calls = [];
        if (!message.TryGetProperty("tool_calls", out var array) || array.ValueKind != JsonValueKind.Array) return calls;

        foreach (var item in array.EnumerateArray())
        {
            var function = item.GetProperty("function");
            var name = function.GetProperty("name").GetString() ?? "";
            JsonObject arguments = [];
            if (function.TryGetProperty("arguments", out var args))
            {
                var node = args.ValueKind == JsonValueKind.String ? TryParse(args.GetString()) : JsonNode.Parse(args.GetRawText());
                if (node is JsonObject obj) arguments = obj;
            }
            calls.Add(new Call(name, arguments));
        }
        return calls;
    }

    private static JsonNode? TryParse(string? json)
    {
        try
        {
            return json is null ? null : JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonObject AssistantMessage(string text, List<Call> calls)
    {
        var message = new JsonObject { ["role"] = "assistant", ["content"] = text };
        if (calls.Count > 0)
        {
            message["tool_calls"] = new JsonArray(calls.Select(c => (JsonNode)new JsonObject
            {
                ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments.DeepClone() },
            }).ToArray());
        }
        return message;
    }

    private static JsonArray BuildTools() =>
        [with(ToolSchemas.All.Select(t => (JsonNode)new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = t.Name,
                ["description"] = t.Description,
                ["parameters"] = JsonNode.Parse(t.InputSchemaJson),
            },
        }).ToArray())];

    /// <summary>
    /// Models that reason write it in the content between think tags when the server does not split it out. A block that was never
    /// closed (the output was cut inside it) goes to the end of the text.
    /// </summary>
    [GeneratedRegex(@"<think>.*?(?:</think>|\z)", RegexOptions.Singleline)]
    private static partial Regex Think();
}
