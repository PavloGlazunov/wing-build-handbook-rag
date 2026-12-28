using FluentAssertions;
using WingBuildHandbook.Core.Ingest;

namespace WingBuildHandbook.Tests.Ingest;

public class TextChunkerTableTests
{
    private const string Header = "| Pad | Timer | DMA |\n|---|---|---|";

    private static string Table(int rows) =>
        Header + string.Concat(Enumerable.Range(1, rows).Select(i => $"\n| S{i} | TIM{i}_CH1 | DMA/DShot |"));

    [Fact]
    public void Chunk_TableLongerThanBudget_SplitsByRowsAndRepeatsTheHeader()
    {
        // Arrange
        var table = Table(rows: 40); // about 1.2 KB, budget below is 600

        // Act
        var chunks = new TextChunker(maxChars: 700, overlapChars: 100).Chunk([new PageText(5, table)]);

        // Assert
        chunks.Count.Should().BeGreaterThan(1);
        chunks.Should().OnlyContain(c => c.Text.StartsWith(Header) && c.Text.Length <= 600);
        var rows = chunks.SelectMany(c => c.Text.Split('\n').Skip(2)).ToList();
        rows.Should().Equal(Table(40).Split('\n').Skip(2), "every row appears once, none is cut");
    }

    [Fact]
    public void Chunk_TableLongerThanBudget_DoesNotPrependTheTailOfThePreviousPiece()
    {
        // Arrange
        var table = Table(rows: 40);

        // Act
        var chunks = new TextChunker(maxChars: 700, overlapChars: 100).Chunk([new PageText(5, table)]);

        // Assert
        chunks.Skip(1).Should().OnlyContain(c => c.Text.StartsWith("| Pad |"));
    }

    [Fact]
    public void Chunk_TableThatFitsTheBudget_StaysWholeWithTheTextAround()
    {
        // Arrange
        var text = "I/O mapping of the board.\n\n" + Table(rows: 3) + "\n\nLED pad uses TIM3.";

        // Act
        var chunks = new TextChunker().Chunk([new PageText(5, text)]);

        // Assert
        chunks.Should().ContainSingle().Which.Text.Should().Be(text);
    }

    [Fact]
    public void Chunk_HugeParagraphThatIsNotATable_StillSplitsAtWhitespace()
    {
        // Arrange
        var text = string.Join(' ', Enumerable.Repeat("| word", 400)); // starts with a pipe but has no separator row

        // Act
        var chunks = new TextChunker(maxChars: 700, overlapChars: 100).Chunk([new PageText(1, text)]);

        // Assert
        chunks.Count.Should().BeGreaterThan(1);
        chunks.Should().OnlyContain(c => c.Text.Length <= 700);
    }

    [Fact]
    public void Chunk_TextAfterATableLongerThanTheBudget_StartsWithoutATailOfTableRows()
    {
        // Arrange
        var text = Table(rows: 40) + "\n\nLED pad uses TIM3.";

        // Act
        var chunks = new TextChunker(maxChars: 700, overlapChars: 100).Chunk([new PageText(5, text)]);

        // Assert
        chunks[^1].Text.Should().Be("LED pad uses TIM3.");
    }

    [Theory]
    [InlineData(120)]
    [InlineData(150)]
    [InlineData(170)]
    [InlineData(200)]
    [InlineData(230)]
    public void Chunk_OverlapTailFromAPackedTable_StartsAtAWholeRow(int overlap)
    {
        // Arrange: a small table shares a chunk with prose; the next chunk's overlap would start in the middle of a row
        var text = "Intro line.\n\n" + Table(rows: 8) + "\n\n" + string.Join(' ', Enumerable.Repeat("prose", 60));

        // Act
        var chunks = new TextChunker(maxChars: 700, overlapChars: overlap).Chunk([new PageText(5, text)]);

        // Assert
        chunks.Count.Should().BeGreaterThan(1);
        chunks[1].Text.Split('\n').Where(l => l.Contains('|')).Should().OnlyContain(l => l.StartsWith('|') && l.EndsWith('|'));
    }
}
