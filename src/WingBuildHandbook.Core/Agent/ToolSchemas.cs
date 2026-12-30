using System.Text.Json.Nodes;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Core.Agent;

public sealed record ToolDefinition(string Name, string Description, string InputSchemaJson);

/// <summary>
/// Strict JSON schemas for the seven advisor tools. Every property is required; optional arguments are
/// nullable so the model always sends the full shape. The API allows 16 union-typed (nullable) parameters over
/// all strict tools together, so the newer numeric arguments are plain numbers with a stated "not given" value.
/// </summary>
public static class ToolSchemas
{
    public const string FindComponents = "find_components";
    public const string GetComponent = "get_component";
    public const string CheckCompatibility = "check_compatibility";
    public const string EstimateBuild = "estimate_build";
    public const string SizePropulsion = "size_propulsion";
    public const string PlanWiring = "plan_wiring";
    public const string SearchDocs = "search_docs";

    public static readonly IReadOnlyList<ToolDefinition> All =
    [
        new(FindComponents,
            "Search the component catalog by type and optional filters. Use nameContains to resolve a part name the user " +
            "mentioned (e.g. 'F405') to its catalog id. Returns summaries; call get_component for the full specification.",
            Obj(new JsonObject
            {
                ["type"] = EnumOf<ComponentType>("Component type to search"),
                ["nameContains"] = Nullable(Str("Case-insensitive substring of the name or id")),
                ["maxWeightGrams"] = Nullable(Num("Maximum weight in grams")),
                ["videoSystem"] = Nullable(EnumOf<VideoSystem>()),
                ["frequencyBand"] = Nullable(EnumOf<FrequencyBand>()),
                ["protocol"] = Nullable(Str("Required protocol, e.g. CRSF, SBUS, UBLOX, DShot")),
                ["cells"] = Nullable(Int("Battery cell count the part must accept")),
            })),
        new(GetComponent,
            "Return the full catalog specification of one component by id.",
            Obj(new JsonObject { ["id"] = Str("Catalog id, as returned by find_components") })),
        new(CheckCompatibility,
            "Run deterministic compatibility rules (power rails, cell count, UART count, protocols, servo/motor outputs, " +
            "video system, take-off weight) over a set of catalog parts with quantities. Call this before recommending a parts list. " +
            "With platform FlyingWing or Plane it also checks what that aircraft asks of the flight controller and ESC on their own: " +
            "outputs for the motor and servos, UARTs, iNav/ArduPilot support, the servo BEC, a 4-in-1 ESC.",
            Obj(new JsonObject
            {
                ["parts"] = Parts(),
                ["platform"] = EnumOf<Platform>("Aircraft the parts are for; Unspecified when the user did not say"),
            })),
        new(EstimateBuild,
            "Estimate all-up weight, wing loading, stall and cruise speed, required thrust and cruise power (drag polar of the " +
            "airframe, or the preset W/kg when its geometry is unknown), endurance, still-air range and the out-and-back radius " +
            "with wind and a reserve, plus control-link and video-link range from link budgets when a receiver and VTX are included. " +
            "limitingFactor names what ends the mission first. Include the airframe, battery, receiver and VTX parts for a full estimate. " +
            "Always relay the returned assumptions and the verification hint to the user.",
            Obj(new JsonObject
            {
                ["parts"] = Parts(),
                ["payloadG"] = Nullable(Num("Extra payload in grams")),
                ["missionPreset"] = Nullable(EnumOf<MissionPreset>("Overrides the airframe's preset")),
                ["cruiseSpeedKmh"] = Nullable(Num("Cruise speed to assume instead of the preset ratio")),
                ["windKmh"] = Nullable(Num("Steady wind in km/h for the out-and-back radius, headwind outbound; default 0")),
                ["controlTxPowerMw"] = Nullable(Num("Radio transmitter output power in mW for the control link; default 250")),
                ["temperatureC"] = Num(TemperatureHelp),
                ["altitudeM"] = Num(AltitudeHelp),
            })),
        new(SizePropulsion,
            "Size the power train of an electric airplane or flying wing, also one that is not in the catalog: stall speed from the wing " +
            "area (or the wing area a wanted stall speed needs), required static thrust and pitch speed from the mission preset, " +
            "propeller options with the motor KV, full-throttle current and ESC rating each needs, and the battery capacity for a " +
            "flight time. Give the numbers the user stated; catalog parts fill in the rest (weights, wing, cells, motor count), and a " +
            "catalog motor with a propeller size is checked at full throttle. A number the user did not give is sent as 0. " +
            "Show the returned markdown verbatim, then relay the assumptions and the verification hint from sizing.",
            Obj(new JsonObject
            {
                ["parts"] = Parts("Catalog parts with quantities; an empty array when the user gave only numbers"),
                ["auwG"] = Num("All-up weight in grams including payload; 0 = add up the parts' weights and payloadG"),
                ["payloadG"] = Num("Extra payload in grams on top of the parts' weights; 0 = none"),
                ["wingAreaDm2"] = Num("Wing area in dm² (100 dm² = 1 m²); 0 = take it from the airframe part or size it from targetStallKmh"),
                ["wingspanMm"] = Num("Wingspan in mm; 0 = take it from the airframe part"),
                ["liftCoefficient"] = Num("Maximum lift coefficient; 0 = airframe part's value or 1.0"),
                ["targetStallKmh"] = Num("Wanted stall speed in km/h, to get the wing area it needs; 0 = not asked"),
                ["cells"] = Int("Battery cell count (S); 0 = take it from the battery part"),
                ["motorCount"] = Int("Number of motors sharing the thrust; 0 = quantity of the motor part, or 1"),
                ["missionPreset"] = Nullable(EnumOf<MissionPreset>("Kind of flying; null = the airframe part's preset, or LongRange")),
                ["targetSpeedKmh"] = Num("Wanted flight speed in km/h; 0 = preset ratio × stall speed"),
                ["maxPropDiameterIn"] = Num("Largest propeller diameter that fits, in inches; 0 = no limit"),
                ["flightTimeMin"] = Num("Wanted flight time in minutes, to get the battery capacity; 0 = not asked"),
                ["temperatureC"] = Num(TemperatureHelp),
                ["altitudeM"] = Num(AltitudeHelp),
            })),
        new(PlanWiring,
            "Plan how to wire a parts list to the flight controller: which UART pad pair each UART peripheral takes (TX and RX crossed), " +
            "which pad powers each part, and which parts connect to the battery or PDB. Pads come from the pinouts in the component catalog, " +
            "not from documents; the result says when a pinout is not verified or missing. Servo, ESC-signal and video wiring is not planned. " +
            "Show the returned markdown table and warnings verbatim, then the mermaid diagram.",
            Obj(new JsonObject { ["parts"] = Parts() })),
        new(SearchDocs,
            "Semantic search over ingested datasheets, pinout diagrams and guides. Use componentId to restrict to one part's " +
            "documents and docType 'guide' for general knowledge. Every pinout or electrical claim must come from these results; " +
            "cite them as [source p.N]. One call per part. A result with coverage.complete false names a part or part number the " +
            "results do not contain: search again as coverage.hint says, or report the gap.",
            Obj(new JsonObject
            {
                ["query"] = Str("What to look for, in the user's own words and language"),
                ["englishQuery"] = Str("The same search in English with datasheet terms (e.g. \"GPS UART pads wiring\"). This is the text that is searched: " +
                                       "the documents are English. Repeat the query if it is already English."),
                ["docType"] = Nullable(new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray(Enum.GetNames<DocType>().Select(n => (JsonNode)n.ToLowerInvariant()).ToArray()),
                }),
                ["componentId"] = Nullable(Str("Restrict to documents of this catalog id")),
                ["topK"] = Nullable(Int("Number of chunks to return, default 5")),
            })),
    ];

    /// <summary>What the model sends for "no temperature given" (strict schemas allow no null here); keep in step with <c>TemperatureHelp</c>.</summary>
    public const double NoTemperatureC = 15;

    /// <summary>What the model sends for "no altitude given"; keep in step with <c>AltitudeHelp</c>.</summary>
    public const double NoAltitudeM = 0;

    private const string TemperatureHelp = "Air temperature at the flying site in °C; send 15 when the user gave none (15 means the standard temperature for the altitude)";
    private const string AltitudeHelp = "Altitude of the flying site above sea level in metres; send 0 when the user gave none";

    private static JsonObject Parts(string description = "Catalog parts with quantities") => new()
    {
        ["type"] = "array",
        ["description"] = description,
        ["items"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["id"] = Str("Catalog id"), ["qty"] = Int("Quantity, at least 1") },
            ["required"] = new JsonArray("id", "qty"),
            ["additionalProperties"] = false,
        },
    };

    private static string Obj(JsonObject properties) => new JsonObject
    {
        ["type"] = "object",
        ["properties"] = properties,
        ["required"] = new JsonArray(properties.Select(p => (JsonNode)p.Key).ToArray()),
        ["additionalProperties"] = false,
    }.ToJsonString();

    private static JsonObject Str(string? description = null) => Typed("string", description);
    private static JsonObject Num(string? description = null) => Typed("number", description);
    private static JsonObject Int(string? description = null) => Typed("integer", description);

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
}
