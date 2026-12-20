using FluentAssertions;
using Microsoft.Extensions.AI;
using WingBuildHandbook.Core.Ingest;

namespace WingBuildHandbook.Tests.Ingest;

public class SemanticChunkerTests
{
    private const string Gps1 = "The GPS module needs 5V and talks UART at 9600 baud by default.";
    private const string Gps2 = "Wire the GPS TX pad to the flight controller RX pad of a free UART.";
    private const string Gps3 = "A GPS lock takes a few minutes outdoors with a clear sky view.";
    private const string Vtx1 = "The VTX runs from 9V and its video pad goes to the camera input.";
    private const string Vtx2 = "Set the VTX channel and power with SmartAudio from the OSD menu.";
    private const string Vtx3 = "A VTX gets hot on the ground, so never power it without an antenna.";

    private static SemanticChunker Chunker(int maxChars = 3200) =>
        new(new TopicEmbedder(), maxChars, minChunkChars: 100, minUnitChars: 20);

    private static Task<IReadOnlyList<ChunkText>> Run(SemanticChunker chunker, params PageText[] pages) =>
        chunker.ChunkAsync(pages, percentile: 90, CancellationToken.None);

    [Fact]
    public async Task Cuts_where_the_topic_shifts()
    {
        var chunks = await Run(Chunker(), new PageText(1, $"{Gps1} {Gps2} {Gps3} {Vtx1} {Vtx2} {Vtx3}"));

        chunks.Should().HaveCount(2);
        chunks[0].Text.Should().Contain("GPS lock").And.NotContain("VTX");
        chunks[1].Text.Should().StartWith("The VTX runs").And.NotContain("GPS");
        chunks.Select(c => c.Index).Should().Equal(0, 1);
    }

    [Fact]
    public async Task One_topic_stays_in_one_chunk()
    {
        var chunks = await Run(Chunker(), new PageText(1, $"{Gps1} {Gps2} {Gps3}"));

        chunks.Should().ContainSingle();
    }

    [Fact]
    public async Task A_short_stretch_is_not_cut_off()
    {
        // Two short VTX sentences after the GPS block add up to under minChunkChars of GPS text before the shift.
        var chunker = new SemanticChunker(new TopicEmbedder(), minChunkChars: 1000, minUnitChars: 20);

        var chunks = await chunker.ChunkAsync([new PageText(1, $"{Gps1} {Gps2} {Gps3} {Vtx1} {Vtx2} {Vtx3}")], 90, CancellationToken.None);

        chunks.Should().ContainSingle();
    }

    [Fact]
    public async Task Chunks_never_span_pages_and_keep_their_page_number()
    {
        var chunks = await Run(Chunker(), new PageText(1, $"{Gps1} {Gps2}"), new PageText(2, $"{Gps3} {Vtx1}"));

        chunks.Select(c => c.Page).Should().Equal(1, 2);
        chunks[0].Text.Should().NotContain("lock");
    }

    [Fact]
    public async Task Markdown_headings_start_a_chunk_and_give_the_heading_path()
    {
        var text = $"# Wiring\n\n## GPS\n\n{Gps1} {Gps2}\n\n## VTX\n\n{Vtx1} {Vtx2}";

        var chunks = await Run(Chunker(), new PageText(3, text));

        chunks.Select(c => c.Heading).Should().Equal("Wiring > GPS", "Wiring > VTX");
        chunks[0].Text.Should().StartWith("# Wiring\n\n## GPS").And.Contain("GPS TX pad").And.NotContain("VTX");
        chunks[1].Text.Should().StartWith("## VTX");
    }

    [Fact]
    public async Task A_short_section_is_not_merged_into_the_next_one()
    {
        var chunker = new SemanticChunker(new TopicEmbedder(), minUnitChars: 60); // "GPS pads TX5 RX5." is a short unit

        var chunks = await chunker.ChunkAsync([new PageText(1, "## GPS\n\nGPS pads TX5 RX5.\n\n## VTX\n\nVTX pads 9V VID G.")], 90, CancellationToken.None);

        chunks.Select(c => c.Heading).Should().Equal("GPS", "VTX");
    }

    [Fact]
    public async Task No_chunk_is_longer_than_the_budget()
    {
        var text = string.Join(" ", Enumerable.Repeat(Gps1, 30));

        var chunks = await Run(Chunker(maxChars: 300), new PageText(1, text));

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().AllSatisfy(c => c.Text.Length.Should().BeLessThanOrEqualTo(300));
    }

    [Fact]
    public async Task A_paragraph_without_sentence_ends_is_split_at_the_budget()
    {
        var text = string.Join(' ', Enumerable.Repeat("gps", 400)); // 1599 chars, no full stop

        var chunks = await Run(Chunker(maxChars: 500), new PageText(null, text));

        chunks.Should().HaveCountGreaterThan(2);
        chunks.Should().AllSatisfy(c => c.Text.Length.Should().BeLessThanOrEqualTo(500));
    }

    [Fact]
    public async Task Line_breaks_inside_a_paragraph_are_kept()
    {
        var text = "UART2 pads TX2 RX2 for the receiver input\nUART5 pads TX5 RX5 for the GPS module input";

        var chunks = await Run(Chunker(), new PageText(1, text));

        chunks.Should().ContainSingle().Which.Text.Should().Be(text);
    }

    [Fact]
    public async Task Empty_pages_give_no_chunks() =>
        (await Run(Chunker(), new PageText(1, "  \n\n "))).Should().BeEmpty();

    /// <summary>Embeds by topic keyword: gps, vtx, anything else, so distances are 0 inside a topic and 1 across.</summary>
    private sealed class TopicEmbedder : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
        {
            var result = new GeneratedEmbeddings<Embedding<float>>();
            foreach (var text in values)
            {
                var lower = text.ToLowerInvariant();
                float[] vector = lower.Contains("gps") ? [1f, 0f, 0f] : lower.Contains("vtx") ? [0f, 1f, 0f] : [0f, 0f, 1f];
                result.Add(new Embedding<float>(vector));
            }
            return Task.FromResult(result);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
