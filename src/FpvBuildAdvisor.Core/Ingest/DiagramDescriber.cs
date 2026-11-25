using System.Security.Cryptography;
using System.Text;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using FpvBuildAdvisor.Core.Claude;

namespace FpvBuildAdvisor.Core.Ingest;

/// <summary>
/// Turns an image-only datasheet page into text by rendering it and asking a vision model to transcribe
/// the pinout. Results are cached on disk so re-ingest never pays twice for the same page.
/// </summary>
public sealed class DiagramDescriber(string cacheDir, Func<byte[], CancellationToken, Task<string>> describe)
{
    /// <summary>Pages with fewer non-whitespace characters than this are treated as diagrams.</summary>
    public const int MinTextChars = 50;

    public const string Prompt =
        "This is a page from a drone flight-controller / peripheral datasheet. Transcribe the pinout diagram as text: " +
        "every pad or pin label, its group (UART n, I2C, power rail, PWM/servo output, etc.), voltage where printed, " +
        "and any wiring notes. List only what is visible; do not infer.";

    public async Task<string> DescribeAsync(string pdfPath, int page, CancellationToken ct)
    {
        Directory.CreateDirectory(cacheDir);
        var cacheFile = Path.Combine(cacheDir, CacheKey(pdfPath, page) + ".md");
        if (File.Exists(cacheFile)) return await File.ReadAllTextAsync(cacheFile, ct);

        var png = PdfPageRenderer.RenderPng(pdfPath, page);
        var text = await describe(png, ct);
        await File.WriteAllTextAsync(cacheFile, text, ct);
        return text;
    }

    /// <summary>The cached description of a page, or null when it was never described. Never calls the vision model.</summary>
    public string? TryGetCached(string pdfPath, int page)
    {
        var cacheFile = Path.Combine(cacheDir, CacheKey(pdfPath, page) + ".md");
        return File.Exists(cacheFile) ? File.ReadAllText(cacheFile) : null;
    }

    public static string CacheKey(string pdfPath, int page)
    {
        var full = Path.GetFullPath(pdfPath);
        // "c:\x" and "C:\x" are the same file but hash differently; shells disagree on the drive letter's case.
        if (full.Length > 1 && full[1] == ':') full = char.ToUpperInvariant(full[0]) + full[1..];
        var length = new FileInfo(full).Length;
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{full}|{page}|{length}")));
    }

    public static bool IsDiagramPage(string pageText) => pageText.Count(c => !char.IsWhiteSpace(c)) < MinTextChars;

    /// <summary>The production describe delegate: sends the PNG to Claude as an image block.</summary>
    public static Func<byte[], CancellationToken, Task<string>> ClaudeDescriber(AnthropicClient client, ClaudeOptions options) =>
        async (png, ct) =>
        {
            var response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = options.Model,
                MaxTokens = ClaudeDefaults.MaxTokens,
                Betas = [ClaudeDefaults.FallbackBeta],
                Fallbacks = new Default(),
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
                            new BetaTextBlockParam { Text = Prompt },
                        },
                    },
                ],
            }, ct);

            return string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
        };
}
