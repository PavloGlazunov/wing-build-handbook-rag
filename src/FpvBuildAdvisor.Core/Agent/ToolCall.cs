using System.Text.Json;
using System.Text.Json.Nodes;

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
