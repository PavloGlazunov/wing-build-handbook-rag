using System.Text.Json;
using System.Text.Json.Nodes;
using WingBuildHandbook.Core.Ingest;

using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Extraction;

/// <summary>
/// Turns datasheet text into a catalog entry with Claude structured outputs. The completion delegate is
/// injected so the parsing/normalization logic is testable without the API.
/// </summary>
public sealed class SpecExtractor(Func<string, string, string, CancellationToken, Task<string>> completeJson)
{
    public const string SystemPrompt =
        "Extract the component's specification from the datasheet text into the given JSON schema. " +
        "Use null for any field the text does not explicitly state. Never guess or infer values. " +
        "Use enum names exactly as listed in the schema. The `id` field must equal the given component id.";

    public const string ManySystemPrompt =
        "Extract the specification of every component the document describes into the given JSON schema. " +
        "A stack (flight controller plus ESC, sometimes a PDB or BEC board) is several components: give each board its own entry. " +
        "Use null for any field the text does not explicitly state. Never guess or infer values. " +
        "Use enum names exactly as listed in the schema. Leave `id` as an empty string.";

    /// <summary>Id prefix of components read from a file the user attached; they live only in that conversation.</summary>
    public const string UploadIdPrefix = "upload-";

    public async Task<string> ExtractJsonAsync(string componentId, string text, CancellationToken ct)
    {
        var raw = await completeJson(SystemPrompt, $"Component id: {componentId}\n\n{text}", ComponentSchema.Json, ct);

        try
        {
            var node = JsonNode.Parse(raw) as JsonObject ?? throw new JsonException("completion is not a JSON object");
            node["id"] = componentId;
            var component = CatalogJson.Deserialize(node.ToJsonString());
            return CatalogJson.Serialize(component);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Spec extraction for '{componentId}' returned invalid JSON: {e.Message}", e);
        }
    }

    /// <summary>
    /// Every component in one attached document. Ids are assigned here, not by the model:
    /// <c>upload-&lt;name&gt;-&lt;type&gt;</c>, unique within the document and against <paramref name="takenIds"/> (ids of other
    /// attachments in the conversation); <see cref="Component.SourceFile"/> is <paramref name="fileName"/>. A voltage, current or weight
    /// that the text never states as a number is dropped (<see cref="ExtractionCheck"/>).
    /// </summary>
    public async Task<IReadOnlyList<Component>> ExtractManyAsync(string fileName, string text, IEnumerable<string>? takenIds, CancellationToken ct)
    {
        var raw = await completeJson(ManySystemPrompt, $"Document: {fileName}\n\n{text}", ComponentSchema.ListJson, ct);

        try
        {
            var items = (JsonNode.Parse(raw) as JsonObject)?["components"] as JsonArray
                ?? throw new JsonException("completion has no components array");
            var ids = new HashSet<string>(takenIds ?? [], StringComparer.OrdinalIgnoreCase);
            var result = new List<Component>();
            foreach (var item in items.OfType<JsonObject>())
            {
                ExtractionCheck.DropUnstated(item, text);
                CleanFreeText(item);
                item["id"] = "pending";
                item["id"] = UniqueId(ids, CatalogJson.Deserialize(item.ToJsonString()), fileName);
                item["sourceFile"] = fileName;
                result.Add(CatalogJson.Deserialize(item.ToJsonString()));
            }
            return result;
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Spec extraction for '{fileName}' returned invalid JSON: {e.Message}", e);
        }
    }

    /// <summary>
    /// The free-text fields of an attached document go to the chat model in tool results (get_component, find_components), so they
    /// are cut to short single lines like a file name in the attachment note (<see cref="UntrustedText"/>).
    /// </summary>
    private static void CleanFreeText(JsonObject item)
    {
        foreach (var (field, max) in new[] { ("name", 60), ("manufacturer", 60), ("notes", 200) })
            if (item[field] is JsonValue value && value.TryGetValue<string>(out var text)) item[field] = UntrustedText.Clean(text, max);

        if (item["features"] is JsonArray features)
        {
            var cleaned = features.Select(f => f?.GetValue<string>()).OfType<string>().Take(20).Select(f => UntrustedText.Clean(f, 80)).ToList();
            features.Clear();
            foreach (var feature in cleaned) features.Add(feature);
        }
    }

    private static string UniqueId(HashSet<string> taken, Component component, string fileName)
    {
        // Cyrillic names normalize to nothing; the file name is the fallback, then a plain word.
        var slug = new[] { component.Name, Path.GetFileNameWithoutExtension(fileName), "part" }
            .Select(ComponentIdNormalizer.Normalize).First(s => s.Length > 0);
        var id = $"{UploadIdPrefix}{slug}-{component.Type.ToString().ToLowerInvariant()}";
        var unique = id;
        for (var n = 2; !taken.Add(unique); n++) unique = $"{id}-{n}";
        return unique;
    }
}
