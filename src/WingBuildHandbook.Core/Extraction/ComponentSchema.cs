using System.Text.Json;
using System.Text.Json.Nodes;

using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Extraction;

/// <summary>
/// JSON Schema for <see cref="Component"/> used with Claude structured outputs. Built in code so enum
/// names and property names cannot drift from the C# model. Every property is required; optional
/// values are expressed as anyOf [type, null].
/// Covers only the fields datasheets carry (FC, GPS, RX, VTX, ESC, camera, servo). Battery, motor and
/// airframe fields stay out: those entries are hand-written, and the API caps a schema at 16
/// union-typed parameters.
/// </summary>
public static class ComponentSchema
{
    public static readonly string Json = Build().ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Several components from one document (a stack: flight controller and ESC): <c>{ "components": [...] }</c>.</summary>
    public static readonly string ListJson = new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject { ["components"] = ArrayOf(Build(), "One entry per board or part the document describes") },
        ["required"] = new JsonArray("components"),
        ["additionalProperties"] = false,
    }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    public static Dictionary<string, JsonElement> AsDictionary() => AsDictionary(Json);

    public static Dictionary<string, JsonElement> AsDictionary(string schemaJson) =>
        JsonDocument.Parse(schemaJson).RootElement.EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone());

    private static JsonObject Build()
    {
        var properties = new JsonObject
        {
            ["id"] = Str("Catalog id, must equal the given component id"),
            ["name"] = Str("Full product name as printed by the manufacturer"),
            ["manufacturer"] = Nullable(Str()),
            ["type"] = EnumOf<ComponentType>(),
            ["weightGrams"] = Nullable(Num("Weight in grams")),
            ["powerInput"] = EnumOf<PowerInput>("How the part is powered: directly from the battery, from a BEC rail, or none (airframe, battery)"),
            ["cellsMin"] = Nullable(Int("Minimum LiPo/Li-ion cell count")),
            ["cellsMax"] = Nullable(Int("Maximum LiPo/Li-ion cell count")),
            ["inputVoltageMinV"] = Nullable(Num()),
            ["inputVoltageMaxV"] = Nullable(Num()),
            ["currentDrawA"] = Nullable(Num("Typical current draw in amps")),
            ["uartCount"] = Nullable(Int("Number of hardware UARTs (flight controllers)")),
            ["needsUart"] = Bool("True when the part is wired to a flight-controller UART (GPS, serial receiver, digital VTX, telemetry ESC)"),
            ["servoOutputs"] = Nullable(Int("PWM/servo outputs on a flight controller")),
            ["motorOutputs"] = Nullable(Int("Motor outputs on a flight controller")),
            ["protocols"] = ArrayOf(Str(), "Supported protocols, e.g. CRSF, SBUS, ELRS, UBLOX, NMEA, DShot, PWM, MSP"),
            ["frequencyBand"] = Nullable(EnumOf<FrequencyBand>()),
            ["outputPowerMw"] = Nullable(Int("RF output power in mW")),
            ["videoSystem"] = EnumOf<VideoSystem>(),
            ["becOutputs"] = ArrayOf(new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject { ["voltage"] = Num(), ["maxCurrentA"] = Num() },
                ["required"] = new JsonArray("voltage", "maxCurrentA"),
                ["additionalProperties"] = false,
            }, "Regulated output rails the part provides"),
            ["maxCurrentA"] = Nullable(Num("Maximum continuous current in amps (ESC, motor)")),
            ["features"] = ArrayOf(Str(), "Notable features, short phrases"),
            ["notes"] = Nullable(Str("Anything important that does not fit the fields")),
        };

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(properties.Select(p => (JsonNode)p.Key).ToArray()),
            ["additionalProperties"] = false,
        };
    }

    private static JsonObject Str(string? description = null) => Typed("string", description);
    private static JsonObject Num(string? description = null) => Typed("number", description);
    private static JsonObject Int(string? description = null) => Typed("integer", description);
    private static JsonObject Bool(string? description = null) => Typed("boolean", description);

    private static JsonObject Typed(string type, string? description)
    {
        var node = new JsonObject { ["type"] = type };
        if (description is not null) node["description"] = description;
        return node;
    }

    private static JsonObject EnumOf<TEnum>(string? description = null) where TEnum : struct, Enum
    {
        var node = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Enum.GetNames<TEnum>().Select(n => (JsonNode)n).ToArray()) };
        if (description is not null) node["description"] = description;
        return node;
    }

    private static JsonObject Nullable(JsonObject inner) =>
        new() { ["anyOf"] = new JsonArray(inner, new JsonObject { ["type"] = "null" }) };

    private static JsonObject ArrayOf(JsonObject items, string? description = null)
    {
        var node = new JsonObject { ["type"] = "array", ["items"] = items };
        if (description is not null) node["description"] = description;
        return node;
    }
}
