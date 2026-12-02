using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

public class RetrievalMetricsTests
{
    private static PageRef P(string source, int page) => new(source, page);

    private static readonly PageRef Gps = P("F405.pdf", 3);
    private static readonly PageRef Uart = P("F405.pdf", 5);

    [Fact]
    public void Recall_is_the_share_of_relevant_pages_found_in_the_top_k()
    {
        var ranked = new[] { P("F405.pdf", 1), Gps, P("M10Q.pdf", 2), Uart };

        RetrievalMetrics.RecallAtK(ranked, [Gps, Uart], k: 3).Should().Be(0.5);
        RetrievalMetrics.RecallAtK(ranked, [Gps, Uart], k: 4).Should().Be(1.0);
    }

    [Fact]
    public void Several_chunks_of_one_page_count_the_page_once()
    {
        var ranked = new[] { Gps, Gps, Gps };

        RetrievalMetrics.RecallAtK(ranked, [Gps, Uart], k: 3).Should().Be(0.5);
    }

    [Fact]
    public void Source_names_match_ignoring_case()
    {
        RetrievalMetrics.RecallAtK([P("f405.PDF", 3)], [Gps], k: 1).Should().Be(1.0);
    }

    [Fact]
    public void Same_page_number_in_another_file_is_not_a_hit()
    {
        RetrievalMetrics.RecallAtK([P("M10Q.pdf", 3)], [Gps], k: 1).Should().Be(0.0);
    }

    [Fact]
    public void Reciprocal_rank_is_one_over_the_rank_of_the_first_relevant_result()
    {
        RetrievalMetrics.ReciprocalRank([P("x.pdf", 1), P("x.pdf", 2), Gps], [Gps, Uart]).Should().BeApproximately(1.0 / 3, 1e-9);
        RetrievalMetrics.ReciprocalRank([Uart, Gps], [Gps, Uart]).Should().Be(1.0);
    }

    [Fact]
    public void Reciprocal_rank_is_zero_when_nothing_relevant_was_found() =>
        RetrievalMetrics.ReciprocalRank([P("x.pdf", 1)], [Gps]).Should().Be(0.0);

    [Fact]
    public void Case_without_relevant_pages_is_rejected()
    {
        var act = () => RetrievalMetrics.RecallAtK([Gps], [], k: 1);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Retrieval_cases_parse_from_jsonl_and_skip_comments()
    {
        const string jsonl = """
            // GPS pads
            {"id":"gps-en","query":"GPS UART pads","lang":"en","componentId":"matek-f405-wte","docType":"diagram","relevant":[{"source":"F405.pdf","page":3}]}

            {"id":"gps-uk","query":"куди паяти GPS","lang":"uk","relevant":[{"source":"F405.pdf","page":3},{"source":"F405.pdf","page":5}]}
            """;

        var cases = RetrievalCase.ParseJsonl(jsonl);

        cases.Should().HaveCount(2);
        cases[0].ComponentId.Should().Be("matek-f405-wte");
        cases[0].DocType.Should().Be("diagram");
        cases[0].Relevant.Should().Equal(Gps);
        cases[1].ComponentId.Should().BeNull();
        cases[1].Lang.Should().Be("uk");
        cases[1].Relevant.Should().HaveCount(2);
    }
}
