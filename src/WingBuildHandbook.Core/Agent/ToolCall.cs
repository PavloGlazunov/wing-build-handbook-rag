using System.Text.Json;
using System.Text.Json.Nodes;

namespace WingBuildHandbook.Core.Agent;

public sealed record ToolCall(string Name, string InputJson)
{
    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The input for display: strict schemas make the model send every optional field, mostly as null, so null fields are dropped
    /// and non-ASCII text is written as is. Arguments whose schema defines a "not given" value are dropped when they carry it:
    /// zeros and an empty parts list of size_propulsion, and the standard atmosphere (15 °C at 0 m) of both estimating tools.
    /// Text that is not JSON comes back unchanged.
    /// </summary>
    public string CompactInput
    {
        get
        {
            try
            {
                var node = WithoutNulls(JsonNode.Parse(InputJson));
                if (node is JsonObject obj) WithoutNotGiven(obj);
                return node?.ToJsonString(Readable) ?? InputJson;
            }
            catch (JsonException)
            {
                return InputJson;
            }
        }
    }

    private void WithoutNotGiven(JsonObject obj)
    {
        if (Name is not (ToolSchemas.SizePropulsion or ToolSchemas.EstimateBuild)) return;

        if (IsNumber(obj["temperatureC"], 15) && IsNumber(obj["altitudeM"], 0))
        {
            obj.Remove("temperatureC");
            obj.Remove("altitudeM");
        }

        if (Name != ToolSchemas.SizePropulsion) return;
        foreach (var key in obj.Where(p => p.Key is not ("altitudeM" or "temperatureC") && IsNumber(p.Value, 0) || p.Value is JsonArray { Count: 0 }).Select(p => p.Key).ToList())
            obj.Remove(key);
    }

    private static bool IsNumber(JsonNode? node, double expected) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.GetValue<double>() == expected;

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
