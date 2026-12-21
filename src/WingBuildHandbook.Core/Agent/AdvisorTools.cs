using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using WingBuildHandbook.Domain.Wiring;

namespace WingBuildHandbook.Core.Agent;

public sealed record SourceRef(string Source, int? Page, string? ComponentId);

/// <summary>One executed tool call: its name, the arguments as the model sent them and the result JSON returned to the model.</summary>
public sealed record ToolInvocation(string Name, string InputJson, string Result);

/// <summary>
/// Executes advisor tool calls against the catalog, the rule engine and the vector store. Every result is
/// compact JSON; failures are reported as <c>{"error": ...}</c> so the model can recover instead of the loop crashing.
/// </summary>
public sealed class AdvisorTools(
    CatalogStore catalog, IDocStore docStore, IEmbeddingGenerator<string, Embedding<float>> embedder, ILogger? logger = null)
{
    public const int DefaultTopK = 5;
    public const int MaxTopK = 50;

    /// <summary>
    /// When set, a search_docs call without componentId or docType is limited to the one catalog part its query names
    /// (<see cref="ComponentRouter"/>). Off by default: on the retrieval eval it changed nothing (EVALS.md, 2026-12-21), and a
    /// filter hides the guides, so wire it in only after a corpus with several similar boards shows a gain.
    /// </summary>
    public bool RouteToNamedComponent { get; set; }

    private readonly ILogger _log = logger ?? NullLogger.Instance;
    private readonly Lazy<ComponentRouter> _router = new(() => new(catalog.All));

    private readonly List<SourceRef> _sources = [];
    private readonly List<DocChunk> _retrieved = [];
    private readonly List<string> _toolTexts = [];

    /// <summary>Chunks returned by search_docs since the last <see cref="ResetSources"/>; the CLI shows them on /sources.</summary>
    public IReadOnlyList<SourceRef> LastSources => _sources;

    public void ResetSources() => _sources.Clear();

    /// <summary>
    /// Every chunk search_docs returned since the conversation started. Kept across turns because a follow-up
    /// answer may cite a chunk retrieved earlier; <see cref="GroundingCheck"/> verifies answers against it.
    /// </summary>
    public IReadOnlyList<DocChunk> RetrievedChunks => _retrieved;

    /// <summary>Text of deterministic tool results that name pads (the wiring plan); answers may repeat it, so the grounding check accepts it.</summary>
    public IReadOnlyList<string> ToolTexts => _toolTexts;

    /// <summary>Every successful tool result of the conversation as returned to the model; the grounding check looks up numbers and component ids in it.</summary>
    public IReadOnlyList<string> ToolResults => _results;

    private readonly List<string> _results = [];
    private readonly List<ToolInvocation> _invocations = [];

    /// <summary>
    /// Whether <see cref="Invocations"/> is filled. Off by default: the results can be large (search_docs chunks), and only the eval
    /// recorder reads them.
    /// </summary>
    public bool TraceInvocations { get; set; }

    /// <summary>Every dispatch of the conversation in order, failed ones included, while <see cref="TraceInvocations"/> is on: what eval record saves.</summary>
    public IReadOnlyList<ToolInvocation> Invocations => _invocations;

    /// <summary>Components read from files the user attached; the tools see them next to the catalog until the conversation resets.</summary>
    public IReadOnlyCollection<Component> Uploaded => _uploaded.Values;

    private readonly Dictionary<string, Component> _uploaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UploadedDatasheet> _sheets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ids of the components attached from files other than <paramref name="fileName"/>; a new attachment must not reuse them (the same file again replaces itself).</summary>
    public IReadOnlyList<string> UploadedIdsExcept(string fileName) =>
        _sheets.Where(s => !s.Key.Equals(fileName, StringComparison.OrdinalIgnoreCase)).SelectMany(s => s.Value.Components).Select(c => c.Id).ToList();

    /// <summary>
    /// Adds the components of an attached document to this conversation. Its pages count as retrieved chunks, so the
    /// grounding check accepts an answer that cites them. Attaching a file again replaces what was read from it before.
    /// </summary>
    public void AddUploaded(UploadedDatasheet sheet)
    {
        if (_sheets.Remove(sheet.FileName, out var previous))
        {
            foreach (var component in previous.Components) _uploaded.Remove(component.Id);
            var pages = previous.Pages.ToHashSet();
            _retrieved.RemoveAll(pages.Contains);
        }
        _sheets[sheet.FileName] = sheet;
        foreach (var component in sheet.Components) _uploaded[component.Id] = component;
        _retrieved.AddRange(sheet.Pages);
    }

    public void ResetConversation()
    {
        _sources.Clear();
        _retrieved.Clear();
        _toolTexts.Clear();
        _results.Clear();
        _invocations.Clear();
        _uploaded.Clear();
        _sheets.Clear();
    }

    private Component? Lookup(string id) => _uploaded.GetValueOrDefault(id) ?? catalog.Get(id);

    public async Task<string> DispatchAsync(string toolName, JsonElement input, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            object result = toolName switch
            {
                ToolSchemas.FindComponents => FindComponents(input),
                ToolSchemas.GetComponent => GetComponent(input),
                ToolSchemas.CheckCompatibility => CheckCompatibility(input),
                ToolSchemas.EstimateBuild => EstimateBuild(input),
                ToolSchemas.SizePropulsion => SizePropulsion(input),
                ToolSchemas.PlanWiring => PlanWiring(input),
                ToolSchemas.SearchDocs => await SearchDocsAsync(input, ct),
                _ => new { error = $"unknown tool '{toolName}'" },
            };
            var json = JsonSerializer.Serialize(result, ToolJson.Options);
            if (!IsErrorResult(json)) _results.Add(json);
            if (TraceInvocations) _invocations.Add(new ToolInvocation(toolName, input.GetRawText(), json));
            _log.LogDebug("Tool {Tool} finished in {ElapsedMs} ms", toolName, stopwatch.ElapsedMilliseconds);
            return json;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Any failure (bad arguments, Qdrant/Vertex down, ...) is reported to the model instead of breaking the loop.
            // A service that cannot be reached is flagged so the model says the search is down instead of answering from memory.
            _log.LogWarning(e, "Tool {Tool} failed after {ElapsedMs} ms", toolName, stopwatch.ElapsedMilliseconds);
            var failure = IsUnavailable(e)
                ? JsonSerializer.Serialize(new { error = $"{toolName}: {e.Message}", unavailable = true }, ToolJson.Options)
                : JsonSerializer.Serialize(new { error = $"{toolName}: {e.Message}" }, ToolJson.Options);
            if (TraceInvocations) _invocations.Add(new ToolInvocation(toolName, input.GetRawText(), failure));
            return failure;
        }
    }

    /// <summary>
    /// Transient failures of the embedding service (no response, 429, 5xx) or the vector store (I/O), as opposed to bad
    /// tool arguments or permanent errors (HTTP 400/401/403, missing file) that the user has to fix.
    /// </summary>
    public static bool IsUnavailable(Exception e) => e switch
    {
        HttpRequestException http => http.StatusCode is null or System.Net.HttpStatusCode.TooManyRequests or >= System.Net.HttpStatusCode.InternalServerError,
        FileNotFoundException or DirectoryNotFoundException => false,
        IOException => true,
        _ => false,
    };

    /// <summary>True when a dispatch result is the error envelope, so the caller can flag the tool_result.</summary>
    public static bool IsErrorResult(string resultJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(resultJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private object FindComponents(JsonElement input)
    {
        var query = new ComponentQuery(
            Type: Arg.Enum<ComponentType>(input, "type") ?? throw new ArgumentException("'type' is required"),
            NameContains: Arg.String(input, "nameContains"),
            MaxWeightGrams: Arg.Double(input, "maxWeightGrams"),
            VideoSystem: Arg.Enum<VideoSystem>(input, "videoSystem"),
            FrequencyBand: Arg.Enum<FrequencyBand>(input, "frequencyBand"),
            Protocol: Arg.String(input, "protocol"),
            Cells: Arg.Int(input, "cells"));

        var results = _uploaded.Values.Where(query.Matches).Concat(catalog.Find(query)).Select(c => new
        {
            id = c.Id,
            name = c.Name,
            type = c.Type,
            weightGrams = c.WeightGrams,
            keySpecs = KeySpecs(c),
        }).ToList();

        return results.Count > 0
            ? new { results }
            : new { results, hint = "No catalog match; try other filters, or search_docs with docType=guide for general advice" };
    }

    private object GetComponent(JsonElement input)
    {
        var id = Arg.String(input, "id") ?? throw new ArgumentException("'id' is required");
        return Lookup(id) is { } component ? component : new { error = $"component '{id}' not found in catalog" };
    }

    private object CheckCompatibility(JsonElement input)
    {
        var (parts, unknownIds) = ResolveParts(input);
        var platform = Arg.Enum<Platform>(input, "platform") ?? Platform.Unspecified;
        return new { issues = CompatibilityChecker.Check(parts, platform), unknownIds };
    }

    private object EstimateBuild(JsonElement input)
    {
        var (parts, unknownIds) = ResolveParts(input);
        var air = Air(input);
        var estimate = BuildEstimator.Estimate(parts,
            payloadG: Arg.Double(input, "payloadG") ?? 0,
            preset: Arg.Enum<MissionPreset>(input, "missionPreset"),
            cruiseSpeedKmh: Arg.Double(input, "cruiseSpeedKmh"),
            windKmh: Arg.Double(input, "windKmh") ?? 0,
            controlTxPowerMw: Arg.Double(input, "controlTxPowerMw"),
            temperatureC: air.TemperatureC,
            altitudeM: air.AltitudeM);
        return unknownIds.Count == 0 ? estimate : new { estimate, unknownIds };
    }

    /// <summary>
    /// Explicit numbers win; what the request leaves at 0 comes from the catalog parts: weights, the airframe's wing,
    /// the battery's cells, the motor's quantity, KV and propeller.
    /// </summary>
    private object SizePropulsion(JsonElement input)
    {
        var (parts, unknownIds) = ResolveParts(input, required: false);
        var airframe = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Airframe)?.Component;
        var battery = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Battery)?.Component;
        var motor = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Motor);

        // The airframe, battery and motors carry most of the weight: without one of them the sum is far too light, and the
        // tables would look precise while sizing a different airplane. Small parts without a weight only add an assumption.
        var explicitAuwG = Arg.Positive(input, "auwG");
        if (explicitAuwG is null && parts.FirstOrDefault(p => p.Component.WeightGrams is null &&
                p.Component.Type is ComponentType.Airframe or ComponentType.Battery or ComponentType.Motor) is { } heavy)
            throw new ArgumentException($"the weight of {heavy.Component.Name} is not in the catalog, so the all-up weight is unknown; " +
                                        "ask the user for the all-up weight and pass it as auwG");

        var partsWeightG = parts.Sum(p => (p.Component.WeightGrams ?? 0) * p.Qty);
        var auwG = explicitAuwG ?? partsWeightG + (Arg.Positive(input, "payloadG") ?? 0);
        if (auwG <= 0)
            throw new ArgumentException("all-up weight unknown: pass auwG, or parts whose weights are in the catalog");

        var explicitCells = Arg.PositiveInt(input, "cells");

        var air = Air(input);
        var sizing = PropulsionSizer.Size(new PropulsionRequest(
            AuwG: auwG,
            WingAreaDm2: Arg.Positive(input, "wingAreaDm2") ?? airframe?.WingAreaDm2,
            WingspanMm: Arg.Positive(input, "wingspanMm") ?? airframe?.WingspanMm,
            Cl: Arg.Positive(input, "liftCoefficient") ?? airframe?.LiftCoefficientCl,
            TargetStallKmh: Arg.Positive(input, "targetStallKmh"),
            Cells: explicitCells ?? battery?.CellsMin ?? battery?.CellsMax,
            CellV: battery is null ? null : battery.NominalCellV ?? (battery.Chemistry == Chemistry.LiIon ? 3.6 : null),
            MotorCount: Arg.PositiveInt(input, "motorCount") ?? motor?.Qty ?? 1,
            Preset: Arg.Enum<MissionPreset>(input, "missionPreset") ?? airframe?.MissionPreset,
            TargetSpeedKmh: Arg.Positive(input, "targetSpeedKmh"),
            MaxPropDiameterIn: Arg.Positive(input, "maxPropDiameterIn"),
            FlightTimeMin: Arg.Positive(input, "flightTimeMin"),
            TemperatureC: air.TemperatureC,
            AltitudeM: air.AltitudeM,
            Motor: motor?.Component is { } m ? new ExistingMotor(m.Name, m.Kv, m.PropDiameterIn, m.PropPitchIn, m.MaxCurrentA, m.MaxThrustG) : null));

        var notes = new List<string>();
        var unknownWeight = explicitAuwG is null
            ? parts.Where(p => p.Component.WeightGrams is null).Select(p => p.Component.Name).ToList()
            : [];
        if (unknownWeight.Count > 0) notes.Add($"Weight unknown for {string.Join(", ", unknownWeight)}; excluded from all-up weight");
        if (explicitCells is null && battery is { CellsMin: { } min, CellsMax: { } max } && min != max)
            notes.Add($"Cell count taken as the battery's minimum, {min}S of {min}–{max}S; pass cells to change it");
        if (notes.Count > 0) sizing = sizing with { Assumptions = [.. notes, .. sizing.Assumptions] };
        return new { markdown = sizing.ToMarkdown(), sizing = sizing.Rounded(), unknownIds };
    }

    /// <summary>
    /// The schema asks for 15 °C and 0 m when the user gave none, so 15 °C means "no temperature": the standard
    /// temperature for the altitude is used, and 15 °C at 0 m is the sea-level standard atmosphere. A user who really
    /// states 15 °C at altitude gets the standard temperature there instead, a few degrees off; that case is rarer
    /// than an altitude without a temperature.
    /// </summary>
    private static (double? TemperatureC, double? AltitudeM) Air(JsonElement input)
    {
        double? temperature = Arg.Double(input, "temperatureC") is { } t && t != 15 ? t : null;
        double? altitude = Arg.Double(input, "altitudeM") is { } a && a != 0 ? a : null;
        return (temperature, altitude);
    }

    private object PlanWiring(JsonElement input)
    {
        var (parts, unknownIds) = ResolveParts(input);
        var plan = WiringPlanner.Plan(parts);
        var markdown = plan.ToMarkdown();
        _toolTexts.Add(markdown);
        return new { markdown, mermaid = plan.ToMermaid(), unknownIds };
    }

    private async Task<object> SearchDocsAsync(JsonElement input, CancellationToken ct)
    {
        var query = Arg.String(input, "query") ?? Arg.String(input, "englishQuery") ?? throw new ArgumentException("'query' is required");
        // The documents are English, so the English wording is what gets searched; the user's own wording is the fallback.
        var searched = string.IsNullOrWhiteSpace(Arg.String(input, "englishQuery")) ? query : Arg.String(input, "englishQuery")!.Trim();
        var docType = Arg.Enum<DocType>(input, "docType");
        var componentId = Arg.String(input, "componentId");
        var topK = Math.Clamp(Arg.Int(input, "topK") ?? DefaultTopK, 1, MaxTopK);

        var vector = await embedder.EmbedQueryAsync(searched, ct);
        IReadOnlyList<SearchHit> hits;

        // No filter from the model: when the question names exactly one catalog part, search that part's documents. A part
        // without ingested documents, or one the question only mentions in passing, would leave the answer empty, so an empty
        // routed search falls back to the unfiltered one.
        if (RouteToNamedComponent && componentId is null && docType is null && _router.Value.Route(query, searched) is { } routed)
        {
            hits = await docStore.SearchAsync(new SearchQuery(vector, searched, docType, routed, topK), ct);
            if (hits.Count > 0)
            {
                _log.LogDebug("search_docs routed to {ComponentId}", routed);
            }
            else
            {
                _log.LogDebug("search_docs routed to {ComponentId}, which has no matching documents; searching all documents", routed);
                hits = await docStore.SearchAsync(new SearchQuery(vector, searched, docType, null, topK), ct);
            }
        }
        else
        {
            hits = await docStore.SearchAsync(new SearchQuery(vector, searched, docType, componentId, topK), ct);
        }
        _sources.AddRange(hits.Select(h => new SourceRef(h.Chunk.Source, h.Chunk.Page, h.Chunk.ComponentId)));
        _retrieved.AddRange(hits.Select(h => h.Chunk));

        var results = hits.Select(h => new
        {
            text = h.Chunk.Text,
            source = h.Chunk.Source,
            page = h.Chunk.Page,
            componentId = h.Chunk.ComponentId,
            docType = h.Chunk.DocType,
            score = Math.Round(h.Score, 3),
        }).ToList();

        return results.Count > 0
            ? new { results }
            : new { results, hint = "No documents matched; the part may not be ingested. Say so instead of guessing." };
    }

    private (List<PartQty> Parts, List<string> UnknownIds) ResolveParts(JsonElement input, bool required = true)
    {
        var parts = new List<PartQty>();
        var unknown = new List<string>();
        if (!input.TryGetProperty("parts", out var partsElement) || partsElement.ValueKind != JsonValueKind.Array)
            return required ? throw new ArgumentException("'parts' must be an array of {id, qty}") : (parts, unknown);

        foreach (var item in partsElement.EnumerateArray())
        {
            var id = Arg.String(item, "id") ?? throw new ArgumentException("part without 'id'");
            var qty = Math.Max(1, Arg.Int(item, "qty") ?? 1);
            if (Lookup(id) is { } component) parts.Add(new PartQty(component, qty));
            else unknown.Add(id);
        }
        return (parts, unknown);
    }

    private static string KeySpecs(Component c)
    {
        var ci = CultureInfo.InvariantCulture;
        var specs = new List<string>();
        if (c.UartCount is { } u) specs.Add($"{u} UART");
        if (c.CellsMin is { } min && c.CellsMax is { } max) specs.Add(min == max ? $"{min}S" : $"{min}–{max}S");
        if (c.ServoOutputs is { } s) specs.Add($"{s} servo out");
        if (c.BecOutputs.Count > 0) specs.Add("BEC " + string.Join("/", c.BecOutputs.Select(b => b.Voltage.ToString("0.#", ci) + "V")));
        if (c.VideoSystem != VideoSystem.None) specs.Add(c.VideoSystem.ToString());
        if (c.FrequencyBand is { } band) specs.Add(band.ToString().Replace("Band", "").Replace('_', '.'));
        if (c.OutputPowerMw is { } mw) specs.Add($"{mw} mW");
        if (c.Protocols.Count > 0) specs.Add(string.Join("/", c.Protocols));
        if (c.CapacityMah is { } mah) specs.Add($"{mah} mAh {c.Chemistry}");
        if (c.Kv is { } kv) specs.Add($"KV{kv}");
        if (c.MaxThrustG is { } thrust) specs.Add($"{thrust.ToString("0", ci)} g thrust");
        if (c.WingspanMm is { } span) specs.Add($"{span.ToString("0", ci)} mm span");
        if (c.WingAreaDm2 is { } area) specs.Add($"{area.ToString("0.#", ci)} dm²");
        if (c.MaxTakeoffWeightG is { } mtow) specs.Add($"MTOW {mtow.ToString("0", ci)} g");
        return string.Join(", ", specs);
    }

    /// <summary>Lenient argument readers: a missing property and an explicit null both mean "not given".</summary>
    private static class Arg
    {
        public static string? String(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        public static double? Double(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

        public static int? Int(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : null;

        /// <summary>For arguments whose schema says "0 = not given": zero and negative values read as missing.</summary>
        public static double? Positive(JsonElement e, string name) => Double(e, name) is { } v && v > 0 ? v : null;

        public static int? PositiveInt(JsonElement e, string name) => Int(e, name) is { } v && v > 0 ? v : null;

        public static TEnum? Enum<TEnum>(JsonElement e, string name) where TEnum : struct, System.Enum
        {
            var text = String(e, name);
            if (text is null) return null;
            return System.Enum.TryParse<TEnum>(text, ignoreCase: true, out var value)
                ? value
                : throw new ArgumentException($"'{text}' is not a valid {typeof(TEnum).Name}; expected one of {string.Join(", ", System.Enum.GetNames<TEnum>())}");
        }
    }
}

/// <summary>JSON convention for tool results: camelCase, enums as names, nulls written (unknown is information), compact.</summary>
public static class ToolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
