using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace WingBuildHandbook.Core.Rendering;

/// <summary>
/// Markdown of a model answer as HTML for a web page. The text comes from a model that read documents, so raw HTML is
/// disabled (tags are escaped, never rendered) and links keep only http, https and mailto targets. Tables are supported.
/// A ```mermaid fence stays an ordinary escaped code block (Markdig's own diagram extension writes the block unescaped,
/// which would let a block close its tag and inject markup); the page script turns <c>code.language-mermaid</c> into a diagram.
/// </summary>
public static class AnswerHtml
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseListExtras()
        .DisableHtml()
        .Build();

    private static readonly string[] SafeSchemes = ["http", "https", "mailto"];

    public static string FromMarkdown(string markdown)
    {
        var document = Markdown.Parse(markdown, Pipeline);
        foreach (var link in document.Descendants<LinkInline>().Where(l => !IsSafe(l.Url)))
            link.Url = "#";
        return document.ToHtml(Pipeline);
    }

    /// <summary>Relative links and the safe schemes pass; "javascript:", "data:", "vbscript:" and the like do not.</summary>
    private static bool IsSafe(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        // Browsers ignore tabs, newlines and leading control characters inside a scheme ("java\tscript:").
        var cleaned = new string(url.Where(c => !char.IsControl(c) && !char.IsWhiteSpace(c)).ToArray());
        var colon = cleaned.IndexOf(':');
        var slash = cleaned.IndexOfAny(['/', '?', '#']);
        if (colon < 0 || (slash >= 0 && slash < colon)) return true;
        return SafeSchemes.Contains(cleaned[..colon], StringComparer.OrdinalIgnoreCase);
    }
}
