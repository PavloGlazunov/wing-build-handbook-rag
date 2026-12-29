using FluentAssertions;
using WingBuildHandbook.Core.Ingest.Tables;

namespace WingBuildHandbook.Tests.Ingest;

public class TextLinesTests
{
    private static TableWord Word(string text, double left, double bottom) => new(text, left, bottom, left + (6 * text.Length), bottom + 10);

    [Fact]
    public void Group_WordsOnTwoBaselines_ReturnsTopLineFirstAndWordsLeftToRight()
    {
        // Arrange
        TableWord[] words = [Word("TX1", 60, 100), Word("GPS", 10, 50), Word("UART1", 10, 100), Word("5V", 40, 50)];

        // Act
        var lines = TextLines.Group(words);

        // Assert
        lines.Select(l => l.Text).Should().Equal("UART1 TX1", "GPS 5V");
        lines[0].Y.Should().BeGreaterThan(lines[1].Y);
    }

    [Fact]
    public void Group_SlightlyOffsetWords_StayOnOneLine()
    {
        // Arrange
        TableWord[] words = [Word("TIM8_CH4", 10, 100), Word("N", 80, 101.5), Word("DMA", 90, 99)];

        // Act
        var lines = TextLines.Group(words);

        // Assert
        lines.Should().ContainSingle().Which.Text.Should().Be("TIM8_CH4 N DMA");
    }

    [Fact]
    public void Group_NoWords_ReturnsEmpty()
    {
        // Arrange
        TableWord[] words = [];

        // Act
        var lines = TextLines.Group(words);

        // Assert
        lines.Should().BeEmpty();
    }
}
