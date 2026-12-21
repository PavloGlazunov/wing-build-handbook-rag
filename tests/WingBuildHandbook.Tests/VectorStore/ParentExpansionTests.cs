using FluentAssertions;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.VectorStore;

public class ParentExpansionTests
{
    private static SearchHit Hit(string text, float score, string? parent = null, string source = "a.pdf", string? component = "fc") =>
        new(new DocChunk(text, source, 1, 0, DocType.Datasheet, component, Parent: parent), score);

    [Fact]
    public void Collapse_SmallHitWithParent_ReplacesHitWithParentText()
    {
        // Arrange
        SearchHit[] input = [Hit("TX2 RX2", 0.9f, parent: "UART2 section: TX2 RX2 and more")];

        // Act
        var hits = ParentExpansion.Collapse(input, 5);

        // Assert
        var hit = hits.Should().ContainSingle().Subject;
        hit.Chunk.Text.Should().Be("UART2 section: TX2 RX2 and more");
        hit.Chunk.Parent.Should().BeNull();
        hit.Score.Should().Be(0.9f);
    }

    [Fact]
    public void Collapse_TwoHitsInOneParent_KeepsBetterOneAndFreesSlot()
    {
        // Arrange
        SearchHit[] input =
        [
            Hit("part one", 0.9f, parent: "P1"),
            Hit("part two", 0.8f, parent: "P1"),
            Hit("other", 0.7f, parent: "P2"),
            Hit("third", 0.6f, parent: "P3"),
        ];

        // Act
        var hits = ParentExpansion.Collapse(input, topK: 3);

        // Assert
        hits.Select(h => h.Chunk.Text).Should().Equal("P1", "P2", "P3");
        hits[0].Score.Should().Be(0.9f);
    }

    [Fact]
    public void Collapse_HitsWithoutParentAboveTopK_PassesThroughAndCutsToTopK()
    {
        // Arrange
        SearchHit[] input = [Hit("a", 0.9f), Hit("b", 0.8f), Hit("c", 0.7f)];

        // Act
        var hits = ParentExpansion.Collapse(input, topK: 2);

        // Assert
        hits.Select(h => h.Chunk.Text).Should().Equal("a", "b");
    }

    [Fact]
    public void Collapse_SameParentTextInOtherDocumentOrComponent_DoesNotMergeHits()
    {
        // Arrange
        SearchHit[] input =
            [Hit("x", 0.9f, parent: "same", source: "a.pdf"), Hit("y", 0.8f, parent: "same", source: "b.pdf"), Hit("z", 0.7f, parent: "same", component: "other")];

        // Act
        var hits = ParentExpansion.Collapse(input, 5);

        // Assert
        hits.Should().HaveCount(3);
    }
}
