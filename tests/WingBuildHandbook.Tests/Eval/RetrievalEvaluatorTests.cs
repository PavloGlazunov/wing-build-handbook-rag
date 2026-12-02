using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

public class RetrievalEvaluatorTests
{
    private static readonly PageRef Gps = new("F405.pdf", 3);
    private static readonly PageRef Other = new("F405.pdf", 9);

    private static RetrievalCase Case(string id, string lang) => new(id, "q", lang, null, null, [Gps]);

    [Fact]
    public async Task Summary_averages_recall_and_rank_per_language()
    {
        var cases = new[] { Case("gps-en", "en"), Case("gps-uk", "uk"), Case("rx-uk", "uk") };
        // en finds the page first, uk finds it second, the last uk case misses it
        var ranked = new Dictionary<string, PageRef[]>
        {
            ["gps-en"] = [Gps, Other],
            ["gps-uk"] = [Other, Gps],
            ["rx-uk"] = [Other],
        };

        var summary = await RetrievalEvaluator.RunAsync(cases, (c, _) => Task.FromResult<IReadOnlyList<PageRef>>(ranked[c.Id]), k: 5, CancellationToken.None);

        summary.Results.Should().HaveCount(3);
        summary.For("en").Should().Be(new RetrievalAggregate(Count: 1, MeanRecall: 1.0, Mrr: 1.0));
        var uk = summary.For("uk");
        uk.Count.Should().Be(2);
        uk.MeanRecall.Should().BeApproximately(0.5, 1e-9);
        uk.Mrr.Should().BeApproximately(0.25, 1e-9); // (1/2 + 0) / 2
        summary.For(null).Count.Should().Be(3);
    }

    [Fact]
    public async Task Recall_only_counts_the_top_k()
    {
        var cases = new[] { Case("gps-en", "en") };

        var summary = await RetrievalEvaluator.RunAsync(cases, (_, _) => Task.FromResult<IReadOnlyList<PageRef>>([Other, Other, Gps]), k: 2, CancellationToken.None);

        summary.For("en").MeanRecall.Should().Be(0.0);
        summary.For("en").Mrr.Should().BeApproximately(1.0 / 3, 1e-9); // rank is not cut at k
    }

    [Fact]
    public async Task Language_without_cases_aggregates_to_zero()
    {
        var summary = await RetrievalEvaluator.RunAsync([Case("a", "en")], (_, _) => Task.FromResult<IReadOnlyList<PageRef>>([Gps]), k: 5, CancellationToken.None);

        summary.For("uk").Should().Be(new RetrievalAggregate(0, 0, 0));
    }
}
