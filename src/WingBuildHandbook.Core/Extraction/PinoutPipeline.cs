using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WingBuildHandbook.Core.Ingest;

using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Extraction;

public sealed record PinoutRunSummary(int Written, int Skipped, IReadOnlyList<string> Problems);

/// <summary>
/// Adds a <c>pinout</c> section to each catalog file from the component's transcribed datasheet pages. PDF pages are read
/// from the vision cache only (run <c>ingest --vision-all</c> first), so this step costs one extraction call per component
/// and never a vision call. An existing pinout is kept; <c>force</c> replaces it unless a person marked it verified.
/// </summary>
public sealed class PinoutPipeline(DataLayout layout, DiagramDescriber describer, PinoutExtractor extractor, ILogger? logger = null)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly ILogger _log = logger ?? NullLogger.Instance;

    public async Task<PinoutRunSummary> RunAsync(string? onlyComponentId, bool force, CancellationToken ct)
    {
        int written = 0, skipped = 0;
        List<string> problems = [];

        var components = layout.EnumerateDocuments()
            .Where(d => d.DocType == DocType.Datasheet && d.ComponentId is not null)
            .GroupBy(d => d.ComponentId!, StringComparer.OrdinalIgnoreCase)
            .Where(g => onlyComponentId is null || string.Equals(g.Key, onlyComponentId, StringComparison.OrdinalIgnoreCase));

        foreach (var component in components)
        {
            ct.ThrowIfCancellationRequested();
            var id = component.Key;
            var target = Path.Combine(layout.CatalogDir, id + ".json");
            if (!File.Exists(target))
            {
                problems.Add($"{id}: no catalog entry; run ingest first");
                continue;
            }

            try
            {
                var root = JsonNode.Parse(File.ReadAllText(target)) as JsonObject ?? throw new JsonException("catalog file is not a JSON object");
                if (root["pinout"] is JsonObject existing)
                {
                    if (!force) { skipped++; continue; }
                    if (existing["verified"]?.GetValue<bool>() == true)
                    {
                        problems.Add($"{id}: the pinout is marked verified and was not overwritten; set verified to false or remove the pinout to regenerate it");
                        continue;
                    }
                }

                var text = BuildText(component.Select(d => d.Path));
                if (text.Length == 0)
                {
                    problems.Add($"{id}: no transcribed datasheet text; run ingest --vision-all first (PDF pages are read from the vision cache)");
                    continue;
                }

                var name = root["name"]?.GetValue<string>() ?? id;
                var pinout = await extractor.ExtractAsync(id, name, text, ct, refresh: force);
                root["pinout"] = JsonSerializer.SerializeToNode(pinout, CatalogJson.Options);
                await AtomicFile.WriteAllTextAsync(target, root.ToJsonString(Indented), ct);
                written++;
                _log.LogInformation("Pinout written for {ComponentId}: {Pads} pads", id, pinout.Pads.Count);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                problems.Add($"{id}: {e.Message}");
                _log.LogError(e, "Pinout extraction failed for {ComponentId}", id);
            }
        }
        return new PinoutRunSummary(written, skipped, problems);
    }

    private string BuildText(IEnumerable<string> paths)
    {
        var text = new StringBuilder();
        foreach (var path in paths)
        {
            var isPdf = Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
            foreach (var page in DocumentLoader.Load(path, DocType.Datasheet, null).Pages)
            {
                var content = isPdf && page.Page is { } number ? describer.TryGetCached(path, number) : page.Text;
                if (string.IsNullOrWhiteSpace(content)) continue;
                var where = page.Page is { } n ? $"{Path.GetFileName(path)} page {n}" : Path.GetFileName(path);
                text.Append("## ").Append(where).Append("\n\n").Append(content.Trim()).Append("\n\n");
            }
        }
        var result = text.ToString().Trim();
        return result.Length > IngestPipeline.MaxExtractionChars ? result[..IngestPipeline.MaxExtractionChars] : result;
    }
}
