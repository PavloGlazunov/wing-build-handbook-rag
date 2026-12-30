using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Embeddings;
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
    private readonly List<string> _results = [];
    private readonly List<ToolInvocation> _invocations = [];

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

    /// <summary>
    /// Whether <see cref="Invocations"/> is filled. Off by default: the results can be large (search_docs chunks), and only the eval
    /// recorder reads them.
    /// </summary>
    public bool TraceInvocations { get; set; }

    /// <summary>Every dispatch of the conversation in order, failed ones included, while <see cref="TraceInvocations"/> is on: what eval record saves.</summary>
    public IReadOnlyList<ToolInvocation> Invocations => _invocations;

    /// <summary>Components read from files the user attached; the tools see them next to the catalog until the conversation resets.</summary>
    public IReadOnlyCollection<Component> Uploaded => _uploaded.Values;

    private readonly Dictionary<string, Component> _uploaded = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, UploadedDatasheet> _sheets = [with(StringComparer.OrdinalIgnoreCase)];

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
        using var span = Telemetry.StartToolCall(toolName);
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
            if (IsErrorResult(json)) span?.SetStatus(ActivityStatusCode.Error, "the tool returned an error result");
            else _results.Add(json);
            if (TraceInvocations) _invocations.Add(new ToolInvocation(toolName, input.GetRawText(), json));
            _log.LogDebug("Tool {Tool} finished in {ElapsedMs} ms", toolName, stopwatch.ElapsedMilliseconds);
            return json;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Any failure (bad arguments, Qdrant/Vertex down, ...) is reported to the model instead of breaking the loop.
            // A service that cannot be reached is flagged so the model says the search is down instead of answering from memory.
            _log.LogWarning(e, "Tool {Tool} failed after {ElapsedMs} ms", toolName, stopwatch.ElapsedMilliseconds);
            span.Fail(e)?.SetTag("fpv.tool.unavailable", IsUnavailable(e));
            var error = $"{toolName}: {e.Message}";
            var failure = IsUnavailable(e)
                ? JsonSerializer.Serialize(new { error, unavailable = true }, ToolJson.Options)
                : JsonSerializer.Serialize(new { error }, ToolJson.Options);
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
            Type: ToolArgs.Enum<ComponentType>(input, "type") ?? throw new ArgumentException("'type' is required"),
            NameContains: ToolArgs.String(input, "nameContains"),
            MaxWeightGrams: ToolArgs.Double(input, "maxWeightGrams"),
            VideoSystem: ToolArgs.Enum<VideoSystem>(input, "videoSystem"),
            FrequencyBand: ToolArgs.Enum<FrequencyBand>(input, "frequencyBand"),
            Protocol: ToolArgs.String(input, "protocol"),
            Cells: ToolArgs.Int(input, "cells"));

        var results = _uploaded.Values.Where(query.Matches).Concat(catalog.Find(query)).Select(c => new
        {
            id = c.Id,
            name = c.Name,
            type = c.Type,
            weightGrams = c.WeightGrams,
            keySpecs = ComponentSummary.KeySpecs(c),
        }).ToList();

        return results.Count > 0
            ? new { results }
            : new { results, hint = "No catalog match; try other filters, or search_docs with docType=guide for general advice" };
    }

    private object GetComponent(JsonElement input)
    {
        var id = ToolArgs.String(input, "id") ?? throw new ArgumentException("'id' is required");
        return Lookup(id) is { } component ? component : new { error = $"component '{id}' not found in catalog" };
    }

    private object CheckCompatibility(JsonElement input)
    {
        var (parts, unknownIds) = ResolveParts(input);
        var platform = ToolArgs.Enum<Platform>(input, "platform") ?? Platform.Unspecified;
        return new { issues = CompatibilityChecker.Check(parts, platform), unknownIds };
    }

    private object EstimateBuild(JsonElement input)
    {
        var (parts, unknownIds) = ResolveParts(input);
        var air = Air(input);
        var estimate = BuildEstimator.Estimate(parts,
            payloadG: ToolArgs.Double(input, "payloadG") ?? 0,
            preset: ToolArgs.Enum<MissionPreset>(input, "missionPreset"),
            cruiseSpeedKmh: ToolArgs.Double(input, "cruiseSpeedKmh"),
            windKmh: ToolArgs.Double(input, "windKmh") ?? 0,
            controlTxPowerMw: ToolArgs.Double(input, "controlTxPowerMw"),
            temperatureC: air.TemperatureC,
            altitudeM: air.AltitudeM);
        return unknownIds.Count == 0 ? estimate : new { estimate, unknownIds };
    }

    /// <summary>Explicit numbers win; what the request leaves at 0 comes from the catalog parts (see <see cref="PropulsionRequestFactory"/>).</summary>
    private object SizePropulsion(JsonElement input)
    {
        var (parts, unknownIds) = ResolveParts(input, required: false);
        var air = Air(input);
        var (request, notes) = PropulsionRequestFactory.FromParts(parts, new PropulsionOverrides(
            AuwG: ToolArgs.Positive(input, "auwG"),
            PayloadG: ToolArgs.Positive(input, "payloadG"),
            WingAreaDm2: ToolArgs.Positive(input, "wingAreaDm2"),
            WingspanMm: ToolArgs.Positive(input, "wingspanMm"),
            Cl: ToolArgs.Positive(input, "liftCoefficient"),
            TargetStallKmh: ToolArgs.Positive(input, "targetStallKmh"),
            Cells: ToolArgs.PositiveInt(input, "cells"),
            MotorCount: ToolArgs.PositiveInt(input, "motorCount"),
            Preset: ToolArgs.Enum<MissionPreset>(input, "missionPreset"),
            TargetSpeedKmh: ToolArgs.Positive(input, "targetSpeedKmh"),
            MaxPropDiameterIn: ToolArgs.Positive(input, "maxPropDiameterIn"),
            FlightTimeMin: ToolArgs.Positive(input, "flightTimeMin"),
            TemperatureC: air.TemperatureC,
            AltitudeM: air.AltitudeM));

        var sizing = PropulsionSizer.Size(request);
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
        double? temperature = ToolArgs.Double(input, "temperatureC") is { } t && t != ToolSchemas.NoTemperatureC ? t : null;
        double? altitude = ToolArgs.Double(input, "altitudeM") is { } a && a != ToolSchemas.NoAltitudeM ? a : null;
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
        var query = ToolArgs.String(input, "query") ?? ToolArgs.String(input, "englishQuery") ?? throw new ArgumentException("'query' is required");
        // The documents are English, so the English wording is what gets searched; the user's own wording is the fallback.
        var english = ToolArgs.String(input, "englishQuery");
        var searched = string.IsNullOrWhiteSpace(english) ? query : english.Trim();
        var docType = ToolArgs.Enum<DocType>(input, "docType");
        var componentId = ToolArgs.String(input, "componentId");
        var topK = Math.Clamp(ToolArgs.Int(input, "topK") ?? DefaultTopK, 1, MaxTopK);

        using var span = Telemetry.StartRetrieval();
        span?.SetTag("gen_ai.request.top_k", topK).SetTag("fpv.search.doc_type", docType?.ToString()).SetTag("fpv.search.component_id", componentId);
        var vector = await embedder.EmbedQueryAsync(searched, ct);

        // No filter from the model: when the question names exactly one catalog part, search that part's documents. A part
        // without ingested documents, or one the question only mentions in passing, would leave the answer empty, so an empty
        // routed search falls back to the unfiltered one.
        var routed = RouteToNamedComponent && componentId is null && docType is null ? _router.Value.Route(query, searched) : null;
        var hits = await docStore.SearchAsync(new SearchQuery(vector, searched, docType, routed ?? componentId, topK), ct);
        if (routed is not null)
        {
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
        var coverage = SearchCoverage.Assess(query, searched, routed ?? componentId, docType, hits, _router.Value);
        span?.SetTag("fpv.search.routed_component_id", routed)
            .SetTag("fpv.search.coverage_gaps", coverage is null ? 0 : coverage.MissingComponentIds.Count + coverage.MissingTerms.Count)
            .SetTag("fpv.search.hits", hits.Count)
            .SetTag("fpv.search.hit_ids", hits.Select(h => $"{h.Chunk.Source}#{h.Chunk.ChunkIndex}").ToArray())
            .SetTag("fpv.search.hit_scores", hits.Select(h => Math.Round(h.Score, 3)).ToArray());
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

        if (results.Count == 0) return new { results, hint = "No documents matched; the part may not be ingested. Say so instead of guessing." };
        return coverage is null ? new { results } : new { results, coverage };
    }

    private (List<PartQty> Parts, List<string> UnknownIds) ResolveParts(JsonElement input, bool required = true)
    {
        List<PartQty> parts = [];
        List<string> unknown = [];
        if (!input.TryGetProperty("parts", out var partsElement) || partsElement.ValueKind != JsonValueKind.Array)
            return required ? throw new ArgumentException("'parts' must be an array of {id, qty}") : (parts, unknown);

        foreach (var item in partsElement.EnumerateArray())
        {
            var id = ToolArgs.String(item, "id") ?? throw new ArgumentException("part without 'id'");
            var qty = Math.Max(1, ToolArgs.Int(item, "qty") ?? 1);
            if (Lookup(id) is { } component) parts.Add(new PartQty(component, qty));
            else unknown.Add(id);
        }
        return (parts, unknown);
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
