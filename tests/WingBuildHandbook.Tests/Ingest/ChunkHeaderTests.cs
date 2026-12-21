using FluentAssertions;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.Ingest;

public class ChunkHeaderTests
{
    [Fact]
    public void EmbedText_DatasheetChunk_PrependsComponentAndSection()
    {
        // Arrange
        var chunk = new DocChunk("TX2 RX2 4V5", "f405.pdf", 3, 0, DocType.Datasheet, "matek-f405-wte", "Wiring > GPS");

        // Act
        var text = ChunkHeader.EmbedText(chunk);

        // Assert
        text.Should().Be(
            "Component: matek-f405-wte\nSection: Wiring > GPS\n\nTX2 RX2 4V5");
    }

    [Fact]
    public void EmbedText_GuideChunkWithoutComponentOrHeading_ReturnsBodyAsIs()
    {
        // Arrange
        var chunk = new DocChunk("body", "setup.md", null, 0, DocType.Guide, null);

        // Act
        var text = ChunkHeader.EmbedText(chunk);

        // Assert
        text.Should().Be("body");
    }
}
