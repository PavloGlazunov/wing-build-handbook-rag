using System.Text.Json;

using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Extraction;

/// <summary>
/// Turns the transcribed datasheet pages of one component into a <see cref="Pinout"/> with Claude structured outputs.
/// The completion delegate is injected so parsing and validation are testable without the API.
/// With a <paramref name="cache"/>, the same component, name and text (same model, prompt and schema) is not sent again; only a
/// completion that parsed is stored, and parsing runs on every read.
/// </summary>
public sealed class PinoutExtractor(Func<string, string, CancellationToken, Task<string>> completeJson, ExtractionCache? cache = null)
{
    public const string SystemPrompt =
        "You read transcriptions of datasheet pages and list the pads and pins of ONE component. " +
        "List only the pads of this component's own board. Pages often also show other devices it connects to " +
        "(a flight controller next to a receiver, a VTX next to a camera): skip their pads. " +
        "Copy each label exactly as printed. Take group and voltage only from what the text states; " +
        "use an empty group and a null voltage when it does not. Never guess or infer a pad, a UART number or a voltage. " +
        "Use the enum names exactly as listed in the schema.";

    private sealed record Response(IReadOnlyList<PinoutPad>? Pads);

    /// <param name="refresh">Ask the model even when the cache holds an answer, and replace that answer. For a retry of an extraction that parsed but was wrong.</param>
    public Task<Pinout> ExtractAsync(string componentId, string componentName, string text, CancellationToken ct, bool refresh = false)
    {
        // The key is the whole user message: the id and name are part of what the model reads, so renaming a part is a new extraction.
        var user = $"Component id: {componentId}\nComponent name: {componentName}\n\n{text}";
        return ExtractionCache.RunAsync(cache, SystemPrompt, PinoutSchema.Json, user, () => completeJson(SystemPrompt, user, ct),
            Parse, $"Pinout extraction for '{componentId}'", ct, refresh);
    }

    private static Pinout Parse(string raw)
    {
        var response = JsonSerializer.Deserialize<Response>(raw, CatalogJson.Options) ?? throw new JsonException("completion is null");
        var pads = (response.Pads ?? throw new JsonException("completion has no pads"))
            .Where(p => !string.IsNullOrWhiteSpace(p.Label))
            .Select(p => p with { Label = p.Label.Trim() })
            .DistinctBy(p => (p.Label.ToUpperInvariant(), p.Function))
            .ToList();
        // A pinout with no pads is no answer: it must not be cached or written over a catalog entry.
        if (pads.Count == 0) throw new JsonException("completion lists no pads");
        return new Pinout(Verified: false, pads);
    }
}
