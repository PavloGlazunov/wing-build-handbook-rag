using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WingBuildHandbook.Core.Eval;

/// <summary>One tool call the model made: the arguments and a hash of the result it got, so a replay can tell when the tool now answers differently.</summary>
public sealed record RecordedToolCall(string Name, JsonElement Input, string ResultHash);

/// <summary>One <see cref="Agent.IModelConversation.SendAsync"/>: the user message, the tool calls of its rounds and the final text.</summary>
public sealed record CassetteExchange(string UserMessage, IReadOnlyList<RecordedToolCall> ToolCalls, string Text, bool EndedNormally);

/// <summary>
/// What the model did for one eval case, saved once from a live run (<c>eval --record</c>) and played back by <c>eval --replay</c>
/// without any model call. A grounding retry is a second exchange. Tool results are not stored: replay runs the tools again, and
/// the stored hash only reports that a result changed since the answer was written.
/// </summary>
public sealed record Cassette(string CaseId, string Question, string Model, DateTimeOffset RecordedAt, IReadOnlyList<CassetteExchange> Exchanges)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        // Ukrainian text stays readable in the file and in the diff.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string FileName(string caseId) => caseId + ".json";

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>Reads a cassette file; a file that is not JSON, or lacks what a replay needs, is a <see cref="JsonException"/>.</summary>
    public static Cassette Parse(string json)
    {
        var cassette = JsonSerializer.Deserialize<Cassette>(json, Options) ?? throw new JsonException("null cassette");
        if (string.IsNullOrEmpty(cassette.CaseId) || cassette.Question is null || cassette.Exchanges is null)
            throw new JsonException("cassette lacks caseId, question or exchanges");
        if (cassette.Exchanges.Any(e => e is null || e.UserMessage is null || e.Text is null || e.ToolCalls is null || e.ToolCalls.Any(c => c is null || c.Name is null || c.ResultHash is null)))
            throw new JsonException("cassette has an incomplete exchange or tool call");
        return cassette;
    }

    /// <summary>
    /// First 16 hex digits of the SHA-256 of a tool result; short enough to read in a diff. Relevance scores are left out: the third
    /// decimal of a search score moves with the embedding build or the index, and that is no reason to record a case again.
    /// </summary>
    public static string HashResult(string resultJson) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(WithoutScores(resultJson))))[..16];

    private static string WithoutScores(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            RemoveScores(node);
            return node?.ToJsonString() ?? json;
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static void RemoveScores(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                obj.Remove("score");
                foreach (var (_, value) in obj) RemoveScores(value);
                break;
            case JsonArray array:
                foreach (var item in array) RemoveScores(item);
                break;
        }
    }
}
