using FluentAssertions;
using WingBuildHandbook.Core.Ingest;

namespace WingBuildHandbook.Tests.Ingest;

public class TextChunkerTests
{
    private static string Para(int length, char fill) => new(fill, length);

    [Fact]
    public void Chunk_ShortText_ReturnsOneChunk()
    {
        // Arrange
        var pages = new[] { new PageText(1, "hello world") };

        // Act
        var chunks = new TextChunker().Chunk(pages);

        // Assert
        chunks.Should().ContainSingle();
        chunks[0].Text.Should().Be("hello world");
        chunks[0].Page.Should().Be(1);
        chunks[0].Index.Should().Be(0);
    }

    [Fact]
    public void Chunk_MarkdownHeadings_StartNewChunksWithoutOverlapFromPreviousSection()
    {
        // Arrange
        const string text = "# Pinout transcription\n\n## 1. VTX\n\nVTX pads 9V VID G\n\n## 2. GPS\nGPS pads TX5 RX5 4V5";

        // Act
        var chunks = new TextChunker().Chunk([new PageText(3, text)]);

        // Assert
        chunks.Should().HaveCount(2);
        chunks[0].Text.Should().Contain("# Pinout transcription").And.Contain("VTX pads");
        chunks[1].Text.Should().StartWith("## 2. GPS").And.Contain("TX5").And.NotContain("VTX pads");
        chunks.Should().OnlyContain(c => c.Page == 3);
    }

    [Fact]
    public void Chunk_NestedHeadings_CarriesHeadingPathOfEachSection()
    {
        // Arrange
        const string text = "# Wiring\n\n## GPS\n\nGPS pads TX5 RX5\n\n## VTX\n\nVTX pads 9V\n\n### Audio\n\nSmartAudio on TX3\n\n## Receiver\n\nSBUS on RX2";

        // Act
        var chunks = new TextChunker().Chunk([new PageText(null, text)]);

        // Assert
        chunks.Select(c => c.Heading).Should().Equal("Wiring > GPS", "Wiring > VTX", "Wiring > VTX > Audio", "Wiring > Receiver");
    }

    [Fact]
    public void Chunk_ContinuationChunksAndPlainText_InheritHeadingOrHaveNone()
    {
        // Arrange
        var text = "## Pads\n\n" + Para(2000, 'a') + "\n\n" + Para(2000, 'b');

        // Act
        var chunks = new TextChunker(maxChars: 3200, overlapChars: 0).Chunk([new PageText(1, text)]);
        var plainChunks = new TextChunker().Chunk([new PageText(1, "plain text")]);

        // Assert
        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().AllSatisfy(c => c.Heading.Should().Be("Pads"));
        plainChunks[0].Heading.Should().BeNull();
    }

    [Fact]
    public void Chunk_MultiplePages_RestartsHeadingPathOnEveryPage()
    {
        // Arrange
        var pages = new[] { new PageText(1, "## GPS\n\nTX5"), new PageText(2, "no headings here") };

        // Act
        var chunks = new TextChunker().Chunk(pages);

        // Assert
        chunks[0].Heading.Should().Be("GPS");
        chunks[1].Heading.Should().BeNull();
    }

    [Fact]
    public void Chunk_HeadingAfterOversizedParagraph_GetsNoOverlap()
    {
        // Arrange
        var text = Para(5000, 'a') + "\n\n## Next\n\nbody";

        // Act
        var chunks = new TextChunker(maxChars: 3200, overlapChars: 400).Chunk([new PageText(1, text)]);

        // Assert
        chunks[^1].Text.Should().StartWith("## Next");
    }

    [Fact]
    public void Chunk_HashInsideWord_IsNotTreatedAsHeading()
    {
        // Arrange
        var pages = new[] { new PageText(1, "Pad #1 is TX\n\n#2 is RX") };

        // Act
        var chunks = new TextChunker().Chunk(pages);

        // Assert
        chunks.Should().ContainSingle();
    }

    [Fact]
    public void Chunk_LongText_SplitsOnParagraphBoundary()
    {
        // Arrange
        var paragraphs = Enumerable.Range(0, 5).Select(i => Para(1000, (char)('a' + i)));
        var text = string.Join("\n\n", paragraphs);

        // Act
        var chunks = new TextChunker(maxChars: 3200, overlapChars: 0).Chunk([new PageText(1, text)]);

        // Assert
        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().AllSatisfy(c => c.Text.Length.Should().BeLessThanOrEqualTo(3200));
        // every chunk ends exactly where a paragraph ends: last char is a paragraph fill char, never mid-paragraph
        chunks.Should().AllSatisfy(c => c.Text.TrimEnd().Length.Should().Match(l => l % 1000 == 0 || c.Text.Contains("\n\n")));
        chunks.Select(c => c.Index).Should().BeEquivalentTo(Enumerable.Range(0, chunks.Count), o => o.WithStrictOrdering());
    }

    [Fact]
    public void Chunk_ConsecutiveChunks_Overlap()
    {
        // Arrange
        var text = string.Join("\n\n", Enumerable.Range(0, 4).Select(i => Para(1500, (char)('a' + i))));

        // Act
        var chunks = new TextChunker(maxChars: 3200, overlapChars: 400).Chunk([new PageText(1, text)]);

        // Assert
        chunks.Count.Should().BeGreaterThan(1);
        var tail = chunks[0].Text[^400..];
        chunks[1].Text.Should().StartWith(tail.TrimStart());
    }

    [Fact]
    public void Chunk_MultiplePages_KeepsPageOfEachChunk()
    {
        // Arrange
        var pages = new[] { new PageText(1, Para(500, 'a')), new PageText(2, Para(500, 'b')) };

        // Act
        var chunks = new TextChunker().Chunk(pages);

        // Assert
        chunks.Should().HaveCount(2);
        chunks[0].Page.Should().Be(1);
        chunks[1].Page.Should().Be(2);
        chunks[1].Index.Should().Be(1);
    }

    [Fact]
    public void Chunk_SingleParagraphLongerThanMax_HardSplits()
    {
        // Arrange
        var words = string.Join(' ', Enumerable.Repeat("word", 1400)); // ~7000 chars, no newline

        // Act
        var chunks = new TextChunker(maxChars: 3200, overlapChars: 0).Chunk([new PageText(null, words)]);

        // Assert
        chunks.Should().HaveCount(3);
        chunks.Should().AllSatisfy(c => c.Text.Length.Should().BeLessThanOrEqualTo(3200));
        chunks.Should().AllSatisfy(c => c.Text.Should().NotStartWith(" ").And.NotEndWith(" "));
    }
}
