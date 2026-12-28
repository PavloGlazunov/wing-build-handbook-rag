using FluentAssertions;
using WingBuildHandbook.Core.Ingest.Tables;

namespace WingBuildHandbook.Tests.Ingest;

public class MarkdownTableTests
{
    [Fact]
    public void Render_Grid_WritesHeaderSeparatorAndRows()
    {
        // Arrange
        var grid = new TableGrid([["Pad", "Pin"], ["S1", "PA8"]]);

        // Act
        var markdown = MarkdownTable.Render(grid);

        // Assert
        markdown.Should().Be("| Pad | Pin |\n|---|---|\n| S1 | PA8 |");
    }

    [Fact]
    public void Render_CellWithPipeAndLineBreak_EscapesPipeAndCollapsesWhitespace()
    {
        // Arrange
        var grid = new TableGrid([["Name", "Note"], ["a|b", "two\n  lines"]]);

        // Act
        var markdown = MarkdownTable.Render(grid);

        // Assert
        markdown.Should().Contain("| a\\|b | two lines |");
    }

    [Fact]
    public void Render_Note_ReturnsTheTextAsIs()
    {
        // Arrange
        var note = new TableNote("Mixing DShot and PWM is restricted into groups.");

        // Act
        var markdown = MarkdownTable.Render(note);

        // Assert
        markdown.Should().Be("Mixing DShot and PWM is restricted into groups.");
    }

    [Fact]
    public void ToMarkdown_GridNoteGrid_SeparatesBlocksWithBlankLine()
    {
        // Arrange
        var table = new DetectedTable(0, 0, 10, 10,
            [new TableGrid([["A", "B"]]), new TableNote("Note"), new TableGrid([["C", "D"]])]);

        // Act
        var markdown = table.ToMarkdown();

        // Assert
        markdown.Should().Be("| A | B |\n|---|---|\n\nNote\n\n| C | D |\n|---|---|");
    }
}
