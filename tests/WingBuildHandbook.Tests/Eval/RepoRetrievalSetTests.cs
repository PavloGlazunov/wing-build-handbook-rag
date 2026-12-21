using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

/// <summary>Checks eval/retrieval.jsonl itself: a labelling slip (a missing pair, a typo in a tag) skews every later baseline.</summary>
public class RepoRetrievalSetTests
{
    private static readonly string[] KnownTags = ["multi-doc", "part-number", "uk-source", "vision"];

    private static IReadOnlyList<RetrievalCase> LoadRepoSet()
    {
        var dir = WingBuildHandbook.Tests.Catalog.RepoCatalogTests.FindRepoDataDir();
        Skip.If(dir is null, "running outside the repo checkout");
        return RetrievalCase.ParseJsonl(File.ReadAllText(Path.Combine(Path.GetDirectoryName(dir)!, "..", "eval", "retrieval.jsonl")));
    }

    [SkippableFact]
    public void ParseJsonl_RepoSet_EveryCaseLabelledWithUniqueIdEndingInItsLanguage()
    {
        // Arrange

        // Act
        var cases = LoadRepoSet();

        // Assert
        cases.Should().HaveCountGreaterThanOrEqualTo(100);
        cases.Select(c => c.Id).Should().OnlyHaveUniqueItems();
        cases.Should().OnlyContain(c => (c.Lang == "en" || c.Lang == "uk") && c.Id.EndsWith("-" + c.Lang, StringComparison.Ordinal));
        cases.Should().OnlyContain(c => c.Query.Trim().Length > 0 && c.Relevant.Count > 0);
        cases.SelectMany(c => c.Tags ?? []).Should().OnlyContain(t => KnownTags.Contains(t));
    }

    [SkippableFact]
    public void ParseJsonl_RepoSet_PdfPagesAreNumberedAndMarkdownGuidesHaveNoPage()
    {
        // Arrange

        // Act
        var cases = LoadRepoSet();
        var pages = cases.SelectMany(c => c.Relevant).ToList();

        // Assert
        pages.Where(p => p.Source.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).Should().OnlyContain(p => p.Page == null);
        pages.Where(p => p.Source.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).Should().OnlyContain(p => p.Page >= 1);
        pages.Should().OnlyContain(p => p.Source.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || p.Source.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact]
    public void ParseJsonl_RepoSet_EveryQuestionHasEnglishAndUkrainianTwinWithSameFiltersLabelsAndTags()
    {
        // Arrange

        // Act
        var cases = LoadRepoSet();
        // An id without its language suffix keeps its whole id as the key, so the assertion below names it.
        var pairs = cases.GroupBy(c => c.Id.EndsWith("-" + c.Lang, StringComparison.Ordinal) ? c.Id[..^(c.Lang.Length + 1)] : c.Id);

        // Assert
        foreach (var pair in pairs)
        {
            pair.Select(c => c.Lang).Should().BeEquivalentTo(["en", "uk"], $"{pair.Key} needs one case per language");
            var (en, uk) = (pair.Single(c => c.Lang == "en"), pair.Single(c => c.Lang == "uk"));
            uk.ComponentId.Should().Be(en.ComponentId, pair.Key);
            uk.DocType.Should().Be(en.DocType, pair.Key);
            uk.Relevant.Should().BeEquivalentTo(en.Relevant, pair.Key);
            (uk.Tags ?? []).Should().BeEquivalentTo(en.Tags ?? [], pair.Key);
        }
    }
}
