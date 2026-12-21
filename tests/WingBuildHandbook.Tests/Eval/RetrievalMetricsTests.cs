using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

public class RetrievalMetricsTests
{
    private static PageRef P(string source, int page) => new(source, page);

    private static readonly PageRef Gps = P("F405.pdf", 3);
    private static readonly PageRef Uart = P("F405.pdf", 5);

    [Fact]
    public void RecallAtK_RelevantPagesInTopK_ReturnsShareOfRelevantPagesFound()
    {
        // Arrange
        var ranked = new[] { P("F405.pdf", 1), Gps, P("M10Q.pdf", 2), Uart };
        PageRef[] relevant = [Gps, Uart];

        // Act
        var recallAt3 = RetrievalMetrics.RecallAtK(ranked, relevant, k: 3);
        var recallAt4 = RetrievalMetrics.RecallAtK(ranked, relevant, k: 4);

        // Assert
        recallAt3.Should().Be(0.5);
        recallAt4.Should().Be(1.0);
    }

    [Fact]
    public void RecallAtK_SeveralChunksOfOnePage_CountsThePageOnce()
    {
        // Arrange
        var ranked = new[] { Gps, Gps, Gps };
        PageRef[] relevant = [Gps, Uart];

        // Act
        var recall = RetrievalMetrics.RecallAtK(ranked, relevant, k: 3);

        // Assert
        recall.Should().Be(0.5);
    }

    [Fact]
    public void RecallAtK_SourceNameInDifferentCase_MatchesIgnoringCase()
    {
        // Arrange
        PageRef[] ranked = [P("f405.PDF", 3)];
        PageRef[] relevant = [Gps];

        // Act
        var recall = RetrievalMetrics.RecallAtK(ranked, relevant, k: 1);

        // Assert
        recall.Should().Be(1.0);
    }

    [Fact]
    public void RecallAtK_SamePageNumberInAnotherFile_IsNotAHit()
    {
        // Arrange
        PageRef[] ranked = [P("M10Q.pdf", 3)];
        PageRef[] relevant = [Gps];

        // Act
        var recall = RetrievalMetrics.RecallAtK(ranked, relevant, k: 1);

        // Assert
        recall.Should().Be(0.0);
    }

    [Fact]
    public void ReciprocalRank_RelevantResultAtVariousRanks_ReturnsOneOverRankOfFirstRelevant()
    {
        // Arrange
        PageRef[] thirdRanked = [P("x.pdf", 1), P("x.pdf", 2), Gps];
        PageRef[] firstRanked = [Uart, Gps];
        PageRef[] relevant = [Gps, Uart];

        // Act
        var third = RetrievalMetrics.ReciprocalRank(thirdRanked, relevant);
        var first = RetrievalMetrics.ReciprocalRank(firstRanked, relevant);

        // Assert
        third.Should().BeApproximately(1.0 / 3, 1e-9);
        first.Should().Be(1.0);
    }

    [Fact]
    public void ReciprocalRank_NothingRelevantFound_ReturnsZero()
    {
        // Arrange
        PageRef[] ranked = [P("x.pdf", 1)];
        PageRef[] relevant = [Gps];

        // Act
        var rank = RetrievalMetrics.ReciprocalRank(ranked, relevant);

        // Assert
        rank.Should().Be(0.0);
    }

    [Fact]
    public void RecallAtK_NoRelevantPages_ThrowsArgumentException()
    {
        // Arrange
        PageRef[] ranked = [Gps];
        PageRef[] relevant = [];

        // Act
        var act = () => RetrievalMetrics.RecallAtK(ranked, relevant, k: 1);

        // Assert
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ParseJsonl_JsonlWithCommentLine_ParsesCasesAndSkipsComments()
    {
        // Arrange
        const string jsonl = """
            // GPS pads
            {"id":"gps-en","query":"GPS UART pads","lang":"en","componentId":"matek-f405-wte","docType":"diagram","relevant":[{"source":"F405.pdf","page":3}]}

            {"id":"gps-uk","query":"куди паяти GPS","lang":"uk","relevant":[{"source":"F405.pdf","page":3},{"source":"F405.pdf","page":5}]}
            """;

        // Act
        var cases = RetrievalCase.ParseJsonl(jsonl);

        // Assert
        cases.Should().HaveCount(2);
        cases[0].ComponentId.Should().Be("matek-f405-wte");
        cases[0].DocType.Should().Be("diagram");
        cases[0].Relevant.Should().Equal(Gps);
        cases[1].ComponentId.Should().BeNull();
        cases[1].Lang.Should().Be("uk");
        cases[1].Relevant.Should().HaveCount(2);
    }
}
