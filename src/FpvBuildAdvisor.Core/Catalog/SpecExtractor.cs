using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using FpvBuildAdvisor.Core.Claude;
using FpvBuildAdvisor.Core.Ingest;

namespace FpvBuildAdvisor.Core.Catalog;

/// <summary>
/// Turns datasheet text into a catalog entry with Claude structured outputs. The completion delegate is
/// injected so the parsing/normalization logic is testable without the API.
/// </summary>
public sealed class SpecExtractor(Func<string, string, string, CancellationToken, Task<string>> completeJson) : ISpecExtractor
{
    public const string SystemPrompt =
        "Extract the component's specification from the datasheet text into the given JSON schema. " +
        "Use null for any field the text does not explicitly state. Never guess or infer values. " +
        "Use enum names exactly as listed in the schema. The `id` field must equal the given component id.";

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

    /// <summary>Production completer: beta Messages call with a JSON-schema output format.</summary>
    public static Func<string, string, string, CancellationToken, Task<string>> ClaudeCompleter(AnthropicClient client, ClaudeOptions options) =>
        async (system, user, _, ct) =>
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
                    Format = new BetaJsonOutputFormat { Schema = ComponentSchema.AsDictionary() },
                },
                Messages = [new BetaUserMessageParam { Content = user }],
            }, ct);

            return string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
        };
}
