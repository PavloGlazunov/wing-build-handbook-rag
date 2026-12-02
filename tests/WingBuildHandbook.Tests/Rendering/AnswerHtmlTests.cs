using FluentAssertions;
using WingBuildHandbook.Core.Rendering;

namespace WingBuildHandbook.Tests.Rendering;

public class AnswerHtmlTests
{
    [Fact]
    public void Raw_html_in_a_model_answer_is_escaped_not_rendered()
    {
        var html = AnswerHtml.FromMarkdown("hi <script>alert(1)</script> <img src=x onerror=alert(2)>");

        html.Should().NotContain("<script").And.NotContain("<img");
        html.Should().Contain("&lt;script&gt;");
    }

    [Fact]
    public void Pipe_tables_become_html_tables()
    {
        var html = AnswerHtml.FromMarkdown("| Device | Pad |\n|---|---|\n| GPS | Rx2 |\n");

        html.Should().Contain("<table>").And.Contain("<td>Rx2</td>");
    }

    [Fact]
    public void A_mermaid_fence_becomes_an_escaped_code_block_the_page_script_turns_into_a_diagram()
    {
        var html = AnswerHtml.FromMarkdown("```mermaid\nflowchart LR\n  a --> b\n```\n");

        html.Should().Contain("<code class=\"language-mermaid\">").And.Contain("a --&gt; b");
    }

    [Fact]
    public void A_code_block_cannot_close_its_own_tags_and_inject_markup()
    {
        var html = AnswerHtml.FromMarkdown("```mermaid\nx</code></pre><script>alert(1)</script>\n```\n");

        html.Should().NotContain("<script");
    }

    [Fact]
    public void Links_to_javascript_are_not_kept_as_links()
    {
        var html = AnswerHtml.FromMarkdown("[x](javascript:alert(1))");

        html.Should().NotContain("href=\"javascript:");
    }

    [Theory]
    [InlineData("[x](JaVaScRiPt:alert(1))")]
    [InlineData("[x](data:text/html;base64,PHNjcmlwdD4=)")]
    [InlineData("[x](vbscript:msgbox(1))")]
    public void Other_dangerous_schemes_are_dropped_whatever_their_case(string markdown)
    {
        AnswerHtml.FromMarkdown(markdown).Should().Contain("href=\"#\"");
    }

    [Theory]
    [InlineData("[x](https://github.com/a/b)", "https://github.com/a/b")]
    [InlineData("[x](mailto:a@b.c)", "mailto:a@b.c")]
    [InlineData("[x](docs/readme.md#top)", "docs/readme.md#top")]
    public void Ordinary_links_are_kept(string markdown, string href)
    {
        AnswerHtml.FromMarkdown(markdown).Should().Contain($"href=\"{href}\"");
    }

    [Fact]
    public void Citations_in_square_brackets_survive_as_text()
    {
        AnswerHtml.FromMarkdown("UART5 [F405-WTE_Manual.pdf p.3].").Should().Contain("[F405-WTE_Manual.pdf p.3]");
    }
}
