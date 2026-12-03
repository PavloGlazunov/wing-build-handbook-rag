using Anthropic;
using Anthropic.Models.Beta.Messages;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Infrastructure.Claude;

/// <summary>
/// The Claude calls behind the Core extractors and the diagram describer. Core takes them as delegates, so its parsing and
/// caching are tested without the API.
/// </summary>
public static class ClaudeCompleters
{
    /// <summary>Completer for <see cref="SpecExtractor"/>: beta Messages call with the JSON-schema output format it passes.</summary>
    public static Func<string, string, string, CancellationToken, Task<string>> Spec(AnthropicClient client, ClaudeOptions options) =>
        (system, user, schema, ct) => CompleteJsonAsync(client, options, system, user, ComponentSchema.AsDictionary(schema), ct);

    /// <summary>Completer for <see cref="PinoutExtractor"/>: beta Messages call with a JSON-schema output format.</summary>
    public static Func<string, string, CancellationToken, Task<string>> Pinout(AnthropicClient client, ClaudeOptions options) =>
        (system, user, ct) => CompleteJsonAsync(client, options, system, user, PinoutSchema.AsDictionary(), ct);

    /// <summary>Describe delegate for <see cref="DiagramDescriber"/>: sends the PNG to Claude as an image block.</summary>
    public static Func<byte[], CancellationToken, Task<string>> Diagram(AnthropicClient client, ClaudeOptions options) =>
        async (png, ct) =>
        {
            var response = await client.Beta.Messages.Create(ClaudeDefaults.WithServerFallback(new MessageCreateParams
            {
                Model = options.ExtractionModelOrDefault,
                MaxTokens = ClaudeDefaults.MaxTokens,
                OutputConfig = new BetaOutputConfig { Effort = Effort.Medium },
                Messages =
                [
                    new BetaUserMessageParam
                    {
                        Content = new List<BetaContentBlockParam>
                        {
                            new BetaImageBlockParam
                            {
                                Source = new BetaBase64ImageSource
                                {
                                    Data = Convert.ToBase64String(png),
                                    MediaType = MediaType.ImagePng,
                                },
                            },
                            new BetaTextBlockParam { Text = DiagramDescriber.Prompt },
                        },
                    },
                ],
            }, options), ct);

            return TextOf(response);
        };

    private static async Task<string> CompleteJsonAsync(
        AnthropicClient client, ClaudeOptions options, string system, string user, Dictionary<string, System.Text.Json.JsonElement> schema, CancellationToken ct)
    {
        var response = await client.Beta.Messages.Create(ClaudeDefaults.WithServerFallback(new MessageCreateParams
        {
            Model = options.ExtractionModelOrDefault,
            MaxTokens = ClaudeDefaults.MaxTokens,
            System = system,
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.Medium,
                Format = new BetaJsonOutputFormat { Schema = schema },
            },
            Messages = [new BetaUserMessageParam { Content = user }],
        }, options), ct);

        return TextOf(response);
    }

    private static string TextOf(BetaMessage response) =>
        string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
}
