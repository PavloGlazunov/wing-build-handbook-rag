using System.Text.Json;
using System.Text.Json.Nodes;

using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Extraction;

/// <summary>
/// JSON Schema for <see cref="Pinout"/> pads, used with Claude structured outputs. Separate from
/// <see cref="ComponentSchema"/>, which is already close to the API's cap of 16 union-typed parameters; this one has one.
/// Every property is required; a pad without a printed group or note uses an empty string.
/// </summary>
public static class PinoutSchema
{
    public static readonly string Json = Build().ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    public static Dictionary<string, JsonElement> AsDictionary() =>
        JsonDocument.Parse(Json).RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());

    private static JsonObject Build()
    {
        var pad = new JsonObject
        {
            ["label"] = Typed("string", "The pad or pin label exactly as printed, e.g. Tx5, 4V5, G, DC-IN"),
            ["function"] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray(Enum.GetNames<PinFunction>().Select(n => (JsonNode)n).ToArray()),
                ["description"] = "What the pad carries. Data is a single-wire control line such as SmartAudio or Tramp.",
            },
            ["group"] = Typed("string", "Group the text assigns the pad to, e.g. UART5 or I2C; empty string when the text gives none"),
            ["voltageV"] = new JsonObject
            {
                ["anyOf"] = new JsonArray(Typed("number", "Voltage printed for a power pad"), new JsonObject { ["type"] = "null" }),
            },
            ["note"] = Typed("string", "Short remark printed with the pad, e.g. 'also supplied via USB'; empty string when none"),
        };

        var padObject = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = pad,
            ["required"] = new JsonArray(pad.Select(p => (JsonNode)p.Key).ToArray()),
            ["additionalProperties"] = false,
        };

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["pads"] = new JsonObject { ["type"] = "array", ["items"] = padObject } },
            ["required"] = new JsonArray("pads"),
            ["additionalProperties"] = false,
        };
    }

    private static JsonObject Typed(string type, string description) => new() { ["type"] = type, ["description"] = description };
}
