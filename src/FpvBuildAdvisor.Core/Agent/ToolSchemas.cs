using System.Text.Json.Nodes;
using FpvBuildAdvisor.Core.Catalog;
using FpvBuildAdvisor.Core.Ingest;

namespace FpvBuildAdvisor.Core.Agent;

public sealed record ToolDefinition(string Name, string Description, string InputSchemaJson);

/// <summary>
/// Strict JSON schemas for the six advisor tools. Every property is required; optional arguments are
/// nullable so the model always sends the full shape.
/// </summary>
public static class ToolSchemas
{
    public const string FindComponents = "find_components";
    public const string GetComponent = "get_component";
    public const string CheckCompatibility = "check_compatibility";
    public const string EstimateBuild = "estimate_build";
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
            "video system, take-off weight) over a set of catalog parts with quantities. Call this before recommending a parts list.",
            Obj(new JsonObject { ["parts"] = Parts() })),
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
            "cite them as [source p.N].",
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

    private static JsonObject Parts() => new()
    {
        ["type"] = "array",
        ["description"] = "Catalog parts with quantities",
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
