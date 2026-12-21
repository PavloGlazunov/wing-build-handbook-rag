using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

public class RetrievalReportTests
{
    private static readonly PageRef Hit = new("F405.pdf", 2);
    private static readonly PageRef Miss = new("F405.pdf", 9);

    private static readonly RetrievalRunInfo Run = new(
        new DateOnly(2026, 12, 17), "286af98-dirty", "Ollama bge-m3", Chunks: 145, Mode: "dense", K: 5, NoDiagrams: false);

    private static async Task<RetrievalSummary> SummaryAsync()
    {
        RetrievalCase[] cases =
        [
            new("gps-en", "q", "en", "matek-f405-wte", null, [Hit]),
            new("gps-uk", "q", "uk", "matek-f405-wte", null, [Hit]),
            new("pn-en", "q", "en", null, null, [Hit], ["part-number"]),
            new("pn-uk", "q", "uk", null, null, [Hit, new PageRef("F405.pdf", 5), new PageRef("F405.pdf", 6)], ["part-number"]),
        ];
        var ranked = new Dictionary<string, PageRef[]>
        {
            ["gps-en"] = [Hit],
            ["gps-uk"] = [Miss, Hit],
            ["pn-en"] = [Miss],
            ["pn-uk"] = [Miss, Hit],
        };
        return await RetrievalEvaluator.RunAsync(cases, (c, _) => Task.FromResult<IReadOnlyList<PageRef>>(ranked[c.Id]), k: 5, CancellationToken.None);
    }

    [Fact]
    public async Task Markdown_RunInfo_HeadsTableWithDateCommitEmbeddingsAndCorpus()
    {
        // Arrange
        var summary = await SummaryAsync();

        // Act
        var md = RetrievalReport.Markdown(summary, Run);

        // Assert
        md.Should().StartWith("### 2026-12-17 · 286af98-dirty · Ollama bge-m3 · dense · top 5 · 145 chunks in collection");
        md.Should().Contain("| Slice | Cases | recall@5 | MRR |");
    }

    [Fact]
    public async Task Markdown_CasesWithFiltersAndTags_HasRowPerLanguageFilterScopeAndTag()
    {
        // Arrange
        var summary = await SummaryAsync();

        // Act
        var md = RetrievalReport.Markdown(summary, Run);

        // Assert
        md.Should().Contain("| all | 4 | 0.58 | 0.50 |"); // recall (1 + 1 + 0 + 1/3) / 4, MRR (1 + 1/2 + 0 + 1/2) / 4
        md.Should().Contain("| en | 2 | 0.50 | 0.50 |");
        md.Should().Contain("| uk | 2 | 0.67 | 0.50 |");
        md.Should().Contain("| filter: component | 2 | 1.00 | 0.75 |");
        md.Should().Contain("| filter: none | 2 | 0.17 | 0.25 |");
        md.Should().Contain("| tag: part-number | 2 | 0.17 | 0.25 |");
        md.Should().NotContain("filter: doctype", "a scope without cases gets no row");
    }

    [Fact]
    public async Task Markdown_CasesMissingRelevantPage_ListsThemWorstFirst()
    {
        // Arrange
        var summary = await SummaryAsync();

        // Act
        var md = RetrievalReport.Markdown(summary, Run);

        // Assert
        md.Should().Contain("Not fully found (recall@5 < 1): pn-en 0.00, pn-uk 0.33");
    }

    [Fact]
    public async Task Markdown_DiagramsExcluded_SaysDiagramChunksWereLeftOut()
    {
        // Arrange
        var summary = await SummaryAsync();
        var run = Run with { NoDiagrams = true };

        // Act
        var md = RetrievalReport.Markdown(summary, run);

        // Assert
        md.Should().StartWith("### 2026-12-17 · 286af98-dirty · Ollama bge-m3 · dense · top 5 · diagrams excluded · 145 chunks in collection");
    }
}
