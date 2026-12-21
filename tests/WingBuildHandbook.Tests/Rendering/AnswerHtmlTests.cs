using FluentAssertions;
using WingBuildHandbook.Core.Rendering;

namespace WingBuildHandbook.Tests.Rendering;

public class AnswerHtmlTests
{
    [Fact]
    public void FromMarkdown_RawHtmlInModelAnswer_IsEscapedNotRendered()
    {
        // Arrange
        const string markdown = "hi <script>alert(1)</script> <img src=x onerror=alert(2)>";

        // Act
        var html = AnswerHtml.FromMarkdown(markdown);

        // Assert
        html.Should().NotContain("<script").And.NotContain("<img");
        html.Should().Contain("&lt;script&gt;");
    }

    [Fact]
    public void FromMarkdown_PipeTable_BecomesHtmlTable()
    {
        // Arrange
        const string markdown = "| Device | Pad |\n|---|---|\n| GPS | Rx2 |\n";

        // Act
        var html = AnswerHtml.FromMarkdown(markdown);

        // Assert
        html.Should().Contain("<table>").And.Contain("<td>Rx2</td>");
    }

    [Fact]
    public void FromMarkdown_MermaidFence_BecomesEscapedCodeBlockThePageScriptTurnsIntoDiagram()
    {
        // Arrange
        const string markdown = "```mermaid\nflowchart LR\n  a --> b\n```\n";

        // Act
        var html = AnswerHtml.FromMarkdown(markdown);

        // Assert
        html.Should().Contain("<code class=\"language-mermaid\">").And.Contain("a --&gt; b");
    }

    [Fact]
    public void FromMarkdown_CodeBlockWithClosingTags_CannotInjectMarkup()
    {
        // Arrange
        const string markdown = "```mermaid\nx</code></pre><script>alert(1)</script>\n```\n";

        // Act
        var html = AnswerHtml.FromMarkdown(markdown);

        // Assert
        html.Should().NotContain("<script");
    }

    [Fact]
    public void FromMarkdown_JavascriptLink_IsNotKeptAsLink()
    {
        // Arrange
        const string markdown = "[x](javascript:alert(1))";

        // Act
        var html = AnswerHtml.FromMarkdown(markdown);

        // Assert
        html.Should().NotContain("href=\"javascript:");
    }

    [Theory]
    [InlineData("[x](JaVaScRiPt:alert(1))")]
    [InlineData("[x](data:text/html;base64,PHNjcmlwdD4=)")]
    [InlineData("[x](vbscript:msgbox(1))")]
    public void FromMarkdown_OtherDangerousSchemesInAnyCase_AreDropped(string markdown)
    {
        // Arrange
        const string expectedHref = "href=\"#\"";

        // Act
        var html = AnswerHtml.FromMarkdown(markdown);

        // Assert
        html.Should().Contain(expectedHref);
    }

    [Theory]
    [InlineData("[x](https://github.com/a/b)", "https://github.com/a/b")]
    [InlineData("[x](mailto:a@b.c)", "mailto:a@b.c")]
    [InlineData("[x](docs/readme.md#top)", "docs/readme.md#top")]
    public void FromMarkdown_OrdinaryLink_IsKept(string markdown, string href)
    {
        // Arrange
        var expectedHref = $"href=\"{href}\"";

        // Act
        var html = AnswerHtml.FromMarkdown(markdown);

        // Assert
        html.Should().Contain(expectedHref);
    }

    [Fact]
    public void FromMarkdown_CitationInSquareBrackets_SurvivesAsText()
    {
        // Arrange
        const string markdown = "UART5 [F405-WTE_Manual.pdf p.3].";

        // Act
        var html = AnswerHtml.FromMarkdown(markdown);

        // Assert
        html.Should().Contain("[F405-WTE_Manual.pdf p.3]");
    }
}
