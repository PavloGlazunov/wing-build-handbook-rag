using FluentAssertions;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.VectorStore;

public class ParentExpansionTests
{
    private static SearchHit Hit(string text, float score, string? parent = null, string source = "a.pdf", string? component = "fc") =>
        new(new DocChunk(text, source, 1, 0, DocType.Datasheet, component, Parent: parent), score);

    [Fact]
    public void Small_hits_are_replaced_by_their_parent_text()
    {
        var hits = ParentExpansion.Collapse([Hit("TX2 RX2", 0.9f, parent: "UART2 section: TX2 RX2 and more")], 5);

        var hit = hits.Should().ContainSingle().Subject;
        hit.Chunk.Text.Should().Be("UART2 section: TX2 RX2 and more");
        hit.Chunk.Parent.Should().BeNull();
        hit.Score.Should().Be(0.9f);
    }

    [Fact]
    public void Two_hits_in_one_parent_keep_the_better_one_and_free_a_slot()
    {
        var hits = ParentExpansion.Collapse(
        [
            Hit("part one", 0.9f, parent: "P1"),
            Hit("part two", 0.8f, parent: "P1"),
            Hit("other", 0.7f, parent: "P2"),
            Hit("third", 0.6f, parent: "P3"),
        ], topK: 3);

        hits.Select(h => h.Chunk.Text).Should().Equal("P1", "P2", "P3");
        hits[0].Score.Should().Be(0.9f);
    }

    [Fact]
    public void Hits_without_a_parent_pass_through_and_the_list_is_cut_to_top_k()
    {
        var hits = ParentExpansion.Collapse([Hit("a", 0.9f), Hit("b", 0.8f), Hit("c", 0.7f)], topK: 2);

        hits.Select(h => h.Chunk.Text).Should().Equal("a", "b");
    }

    [Fact]
    public void The_same_parent_text_in_another_document_is_not_merged()
    {
        var hits = ParentExpansion.Collapse(
            [Hit("x", 0.9f, parent: "same", source: "a.pdf"), Hit("y", 0.8f, parent: "same", source: "b.pdf"), Hit("z", 0.7f, parent: "same", component: "other")], 5);

        hits.Should().HaveCount(3);
    }
}
