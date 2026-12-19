using FluentAssertions;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.Ingest;

public class ChunkHeaderTests
{
    [Fact]
    public void Datasheet_chunk_gets_component_and_section()
    {
        var chunk = new DocChunk("TX2 RX2 4V5", "f405.pdf", 3, 0, DocType.Datasheet, "matek-f405-wte", "Wiring > GPS");

        ChunkHeader.EmbedText(chunk).Should().Be(
            "Component: matek-f405-wte\nSection: Wiring > GPS\n\nTX2 RX2 4V5");
    }

    [Fact]
    public void Guide_chunk_without_component_or_heading_is_embedded_as_is()
    {
        var chunk = new DocChunk("body", "setup.md", null, 0, DocType.Guide, null);

        ChunkHeader.EmbedText(chunk).Should().Be("body");
    }
}
