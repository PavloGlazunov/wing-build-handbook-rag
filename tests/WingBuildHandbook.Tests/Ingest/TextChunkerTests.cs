using FluentAssertions;
using WingBuildHandbook.Core.Ingest;

namespace WingBuildHandbook.Tests.Ingest;

public class TextChunkerTests
{
    private static string Para(int length, char fill) => new string(fill, length);

    [Fact]
    public void Short_text_is_one_chunk()
    {
        var chunks = new TextChunker().Chunk([new PageText(1, "hello world")]);

        chunks.Should().ContainSingle();
        chunks[0].Text.Should().Be("hello world");
        chunks[0].Page.Should().Be(1);
        chunks[0].Index.Should().Be(0);
    }

    [Fact]
    public void Markdown_headings_start_new_chunks_without_overlap_from_the_previous_section()
    {
        const string text = "# Pinout transcription\n\n## 1. VTX\n\nVTX pads 9V VID G\n\n## 2. GPS\nGPS pads TX5 RX5 4V5";

        var chunks = new TextChunker().Chunk([new PageText(3, text)]);

        chunks.Should().HaveCount(2);
        chunks[0].Text.Should().Contain("# Pinout transcription").And.Contain("VTX pads");
        chunks[1].Text.Should().StartWith("## 2. GPS").And.Contain("TX5").And.NotContain("VTX pads");
        chunks.Should().OnlyContain(c => c.Page == 3);
    }

    [Fact]
    public void Chunks_carry_the_heading_path_of_their_section()
    {
        const string text = "# Wiring\n\n## GPS\n\nGPS pads TX5 RX5\n\n## VTX\n\nVTX pads 9V\n\n### Audio\n\nSmartAudio on TX3\n\n## Receiver\n\nSBUS on RX2";

        var chunks = new TextChunker().Chunk([new PageText(null, text)]);

        chunks.Select(c => c.Heading).Should().Equal("Wiring > GPS", "Wiring > VTX", "Wiring > VTX > Audio", "Wiring > Receiver");
    }

    [Fact]
    public void Continuation_chunks_inherit_the_heading_and_text_without_headings_has_none()
    {
        var text = "## Pads\n\n" + Para(2000, 'a') + "\n\n" + Para(2000, 'b');

        var chunks = new TextChunker(maxChars: 3200, overlapChars: 0).Chunk([new PageText(1, text)]);

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().AllSatisfy(c => c.Heading.Should().Be("Pads"));
        new TextChunker().Chunk([new PageText(1, "plain text")])[0].Heading.Should().BeNull();
    }

    [Fact]
    public void Heading_path_restarts_on_every_page()
    {
        var chunks = new TextChunker().Chunk([new PageText(1, "## GPS\n\nTX5"), new PageText(2, "no headings here")]);

        chunks[0].Heading.Should().Be("GPS");
        chunks[1].Heading.Should().BeNull();
    }

    [Fact]
    public void Heading_after_an_oversized_paragraph_gets_no_overlap()
    {
        var text = Para(5000, 'a') + "\n\n## Next\n\nbody";

        var chunks = new TextChunker(maxChars: 3200, overlapChars: 400).Chunk([new PageText(1, text)]);

        chunks[^1].Text.Should().StartWith("## Next");
    }

    [Fact]
    public void Hash_inside_a_word_is_not_a_heading() =>
        new TextChunker().Chunk([new PageText(1, "Pad #1 is TX\n\n#2 is RX")]).Should().ContainSingle();

    [Fact]
    public void Long_text_splits_on_paragraph_boundary()
    {
        var paragraphs = Enumerable.Range(0, 5).Select(i => Para(1000, (char)('a' + i)));
        var text = string.Join("\n\n", paragraphs);

        var chunks = new TextChunker(maxChars: 3200, overlapChars: 0).Chunk([new PageText(1, text)]);

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().AllSatisfy(c => c.Text.Length.Should().BeLessThanOrEqualTo(3200));
        // every chunk ends exactly where a paragraph ends: last char is a paragraph fill char, never mid-paragraph
        chunks.Should().AllSatisfy(c => c.Text.TrimEnd().Length.Should().Match(l => l % 1000 == 0 || c.Text.Contains("\n\n")));
        chunks.Select(c => c.Index).Should().BeEquivalentTo(Enumerable.Range(0, chunks.Count), o => o.WithStrictOrdering());
    }

    [Fact]
    public void Consecutive_chunks_overlap()
    {
        var text = string.Join("\n\n", Enumerable.Range(0, 4).Select(i => Para(1500, (char)('a' + i))));

        var chunks = new TextChunker(maxChars: 3200, overlapChars: 400).Chunk([new PageText(1, text)]);

        chunks.Count.Should().BeGreaterThan(1);
        var tail = chunks[0].Text[^400..];
        chunks[1].Text.Should().StartWith(tail.TrimStart());
    }

    [Fact]
    public void Chunks_keep_their_page()
    {
        var chunks = new TextChunker().Chunk([new PageText(1, Para(500, 'a')), new PageText(2, Para(500, 'b'))]);

        chunks.Should().HaveCount(2);
        chunks[0].Page.Should().Be(1);
        chunks[1].Page.Should().Be(2);
        chunks[1].Index.Should().Be(1);
    }

    [Fact]
    public void Single_paragraph_longer_than_max_is_hard_split()
    {
        var words = string.Join(' ', Enumerable.Repeat("word", 1400)); // ~7000 chars, no newline

        var chunks = new TextChunker(maxChars: 3200, overlapChars: 0).Chunk([new PageText(null, words)]);

        chunks.Should().HaveCount(3);
        chunks.Should().AllSatisfy(c => c.Text.Length.Should().BeLessThanOrEqualTo(3200));
        chunks.Should().AllSatisfy(c => c.Text.Should().NotStartWith(" ").And.NotEndWith(" "));
    }
}
