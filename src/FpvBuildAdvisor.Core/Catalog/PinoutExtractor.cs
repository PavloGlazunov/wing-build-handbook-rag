using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using FpvBuildAdvisor.Core.Claude;

namespace FpvBuildAdvisor.Core.Catalog;

public interface IPinoutExtractor
{
    Task<Pinout> ExtractAsync(string componentId, string componentName, string text, CancellationToken ct);
}

/// <summary>
/// Turns the transcribed datasheet pages of one component into a <see cref="Pinout"/> with Claude structured outputs.
/// The completion delegate is injected so parsing and validation are testable without the API.
/// </summary>
public sealed class PinoutExtractor(Func<string, string, CancellationToken, Task<string>> completeJson) : IPinoutExtractor
{
    public const string SystemPrompt =
        "You read transcriptions of datasheet pages and list the pads and pins of ONE component. " +
        "List only the pads of this component's own board. Pages often also show other devices it connects to " +
        "(a flight controller next to a receiver, a VTX next to a camera): skip their pads. " +
        "Copy each label exactly as printed. Take group and voltage only from what the text states; " +
        "use an empty group and a null voltage when it does not. Never guess or infer a pad, a UART number or a voltage. " +
        "Use the enum names exactly as listed in the schema.";

    private sealed record Response(IReadOnlyList<PinoutPad> Pads);

    public async Task<Pinout> ExtractAsync(string componentId, string componentName, string text, CancellationToken ct)
    {
        var user = $"Component id: {componentId}\nComponent name: {componentName}\n\n{text}";
        var raw = await completeJson(SystemPrompt, user, ct);

        try
        {
            var response = JsonSerializer.Deserialize<Response>(raw, CatalogJson.Options) ?? throw new JsonException("completion is null");
            var pads = response.Pads
                .Where(p => !string.IsNullOrWhiteSpace(p.Label))
                .Select(p => p with { Label = p.Label.Trim() })
                .DistinctBy(p => (p.Label.ToUpperInvariant(), p.Function))
                .ToList();
            return new Pinout(Verified: false, pads);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Pinout extraction for '{componentId}' returned invalid JSON: {e.Message}", e);
        }
    }

    /// <summary>Production completer: beta Messages call with a JSON-schema output format.</summary>
    public static Func<string, string, CancellationToken, Task<string>> ClaudeCompleter(AnthropicClient client, ClaudeOptions options) =>
        async (system, user, ct) =>
        {
            var response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = options.Model,
                MaxTokens = ClaudeDefaults.MaxTokens,
                Betas = [ClaudeDefaults.FallbackBeta],
                Fallbacks = new Default(),
                System = system,
                OutputConfig = new BetaOutputConfig
                {
                    Effort = Effort.Medium,
                    Format = new BetaJsonOutputFormat { Schema = PinoutSchema.AsDictionary() },
                },
                Messages = [new BetaUserMessageParam { Content = user }],
            }, ct);

            return string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
        };
}
