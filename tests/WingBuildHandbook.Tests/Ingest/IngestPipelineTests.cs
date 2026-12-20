using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Ingest;

public class IngestPipelineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fpv-ingest").FullName;
    private readonly FakeDocStore _store = new();
    private readonly FakeEmbeddingGenerator _embedder = new();
    private int _visionCalls;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private IngestPipeline Pipeline(RecordingExtractor? extractor = null)
    {
        var layout = new DataLayout(_root);
        var describer = new DiagramDescriber(layout.CacheDir, (_, _) =>
        {
            _visionCalls++;
            return Task.FromResult("PAD TX2 RX2 4V5");
        });
        return new IngestPipeline(layout, new TextChunker(), describer, _embedder, _store, extractor?.Extractor, semanticChunker: new SemanticChunker(_embedder));
    }

    private static IngestOptions Options(string root, bool force = false) => new(root, force, VisionAll: false);

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void WritePdf(string relative, params string[] pages)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, DocumentLoaderTests.BuildPdf(pages));
    }

    [Fact]
    public async Task Ingests_markdown_guide_into_chunks_with_guide_doctype()
    {
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");

        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        summary.Documents.Should().Be(1);
        summary.Chunks.Should().Be(1);
        var chunk = _store.Points.Values.Should().ContainSingle().Subject.Chunk;
        chunk.DocType.Should().Be(DocType.Guide);
        chunk.ComponentId.Should().BeNull();
        chunk.Source.Should().Be("a.md");
        _store.EnsureCalls.Should().Be(1);
    }

    [Fact]
    public async Task Datasheet_chunks_carry_component_id()
    {
        Write("datasheets/Matek F405 WTE/x.md", "UART2 on pads TX2/RX2.");

        await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        var chunk = _store.Points.Values.Single().Chunk;
        chunk.ComponentId.Should().Be("matek-f405-wte");
        chunk.DocType.Should().Be(DocType.Datasheet);
    }

    [Fact]
    public async Task Embeds_chunk_with_context_header_but_stores_the_raw_text()
    {
        Write("datasheets/Matek F405 WTE/x.md", "# Wiring\n\n## GPS\n\nGPS pads TX5 RX5");

        await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        _embedder.Inputs.Should().ContainSingle().Which.Should()
            .StartWith("Component: matek-f405-wte\nSection: Wiring > GPS\n\n").And.EndWith("GPS pads TX5 RX5");
        _store.Points.Values.Single().Chunk.Text.Should().NotContain("Component:");
    }

    [Fact]
    public async Task Semantic_chunking_option_cuts_with_the_semantic_chunker()
    {
        Write("guides/a.md", "# Wiring\n\n## GPS\n\nGPS pads TX5 RX5.\n\n## VTX\n\nVTX pads 9V VID G.");

        await Pipeline().RunAsync(Options(_root) with { Chunking = ChunkingStrategy.Semantic }, CancellationToken.None);

        _store.Points.Values.Select(p => p.Chunk).OrderBy(c => c.ChunkIndex).Select(c => c.Heading)
            .Should().Equal("Wiring > GPS", "Wiring > VTX");
        _embedder.Inputs.Should().Contain(i => i.StartsWith("## GPS") || i.Contains("GPS pads"), "units are embedded to find the cuts");
    }

    [Fact]
    public async Task Small_to_big_embeds_small_pieces_and_stores_the_parent_text()
    {
        var paragraphs = Enumerable.Range(0, 6).Select(i => $"Paragraph {i} " + new string((char)('a' + i), 500));
        Write("guides/a.md", string.Join("\n\n", paragraphs));

        await Pipeline().RunAsync(Options(_root) with { Chunking = ChunkingStrategy.SmallToBig, ChildChars = 1200 }, CancellationToken.None);

        var chunks = _store.Points.Values.Select(p => p.Chunk).OrderBy(c => c.ChunkIndex).ToList();
        chunks.Should().HaveCountGreaterThan(2);
        chunks.Should().AllSatisfy(c => c.Text.Length.Should().BeLessThanOrEqualTo(1200));
        chunks.Count(c => c.Parent is not null).Should().BeGreaterThan(1);
        chunks.Where(c => c.Parent is not null).Should().AllSatisfy(c => c.Parent.Should().Contain(c.Text).And.NotBe(c.Text));
        chunks.Select(c => c.ChunkIndex).Should().Equal(Enumerable.Range(0, chunks.Count));
        _embedder.Inputs.Should().AllSatisfy(i => i.Length.Should().BeLessThan(1400), "only the small pieces are embedded");
    }

    [Fact]
    public async Task Small_to_big_keeps_a_chunk_that_fits_in_one_piece_without_a_parent()
    {
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");

        await Pipeline().RunAsync(Options(_root) with { Chunking = ChunkingStrategy.SmallToBig }, CancellationToken.None);

        _store.Points.Values.Single().Chunk.Parent.Should().BeNull();
    }

    [Fact]
    public async Task Pages_below_text_threshold_go_to_vision()
    {
        WritePdf("datasheets/fc/sheet.pdf", "A", string.Join(" ", Enumerable.Repeat("UART pad description", 10)));

        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        _visionCalls.Should().Be(1);
        summary.VisionPages.Should().Be(1);
        var chunks = _store.Points.Values.Select(p => p.Chunk).OrderBy(c => c.ChunkIndex).ToList();
        chunks.Should().HaveCount(2);
        chunks[0].DocType.Should().Be(DocType.Diagram);
        chunks[0].Page.Should().Be(1);
        chunks[0].Text.Should().Contain("TX2");
        chunks[1].DocType.Should().Be(DocType.Datasheet);
    }

    [Fact]
    public async Task Reingesting_a_shorter_document_removes_its_stale_chunks()
    {
        var paragraph = new string('x', 3000);
        Write("guides/setup.md", string.Join("\n\n", paragraph, paragraph, paragraph));
        Write("guides/other.md", "Other guide");
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);
        _store.Points.Values.Count(p => p.Chunk.Source == "setup.md").Should().BeGreaterThan(1);

        Write("guides/setup.md", "Short now");
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        _store.Points.Values.Where(p => p.Chunk.Source == "setup.md").Should().ContainSingle()
            .Which.Chunk.Text.Should().Contain("Short now");
        _store.Points.Values.Should().ContainSingle(p => p.Chunk.Source == "other.md");
    }

    [Fact]
    public async Task Vision_all_describes_datasheet_pages_but_not_guide_pages()
    {
        var text = string.Join(" ", Enumerable.Repeat("UART pad description", 10));
        WritePdf("datasheets/fc/sheet.pdf", text, text);
        WritePdf("guides/setup.pdf", text, text, text);

        var summary = await Pipeline().RunAsync(new IngestOptions(_root, ForceCatalog: false, VisionAll: true), CancellationToken.None);

        _visionCalls.Should().Be(2);
        summary.VisionPages.Should().Be(2);
        _store.Points.Values.Select(p => p.Chunk).Where(c => c.Source == "setup.pdf")
            .Should().OnlyContain(c => c.DocType == DocType.Guide);
    }

    [Fact]
    public async Task Fully_blank_pdf_routes_every_page_to_vision_and_reports()
    {
        WritePdf("datasheets/fc/blank.pdf", "", "", "");

        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        summary.VisionPages.Should().Be(3);
        _store.Points.Values.Should().HaveCount(3).And.AllSatisfy(p => p.Chunk.DocType.Should().Be(DocType.Diagram));
    }

    [Fact]
    public async Task Run_twice_upserts_same_ids()
    {
        Write("guides/a.md", "one");
        Write("datasheets/fc/b.md", "two");
        var pipeline = Pipeline();

        await pipeline.RunAsync(Options(_root), CancellationToken.None);
        var first = _store.Points.Count;
        await pipeline.RunAsync(Options(_root), CancellationToken.None);

        _store.Points.Count.Should().Be(first).And.Be(2);
    }

    [Fact]
    public async Task Writes_catalog_json_only_when_missing_unless_forced()
    {
        Write("datasheets/Matek F405 WTE/x.md", "spec text");
        var catalogFile = Path.Combine(_root, "catalog", "matek-f405-wte.json");
        var extractor = new RecordingExtractor();

        var s1 = await Pipeline(extractor).RunAsync(Options(_root), CancellationToken.None);
        File.WriteAllText(catalogFile, "{\"edited\":true}");
        var s2 = await Pipeline(extractor).RunAsync(Options(_root), CancellationToken.None);
        var s3 = await Pipeline(extractor).RunAsync(Options(_root, force: true), CancellationToken.None);

        s1.CatalogWritten.Should().Be(1);
        s2.CatalogWritten.Should().Be(0);
        s3.CatalogWritten.Should().Be(1);
        extractor.Calls.Should().Be(2);
        extractor.LastUser.Should().StartWith("Component id: matek-f405-wte").And.Contain("spec text");
        var written = CatalogJson.Deserialize(File.ReadAllText(catalogFile));
        written.Id.Should().Be("matek-f405-wte");
        written.Name.Should().Be("Extracted");
    }

    [Fact]
    public async Task A_failing_document_is_reported_and_the_rest_is_ingested()
    {
        Write("guides/good.md", "fine text");
        var corrupt = Path.Combine(_root, "guides", "broken.pdf");
        File.WriteAllBytes(corrupt, [1, 2, 3, 4, 5]);

        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        summary.Documents.Should().Be(2);
        summary.Failed.Should().Be(1);
        summary.Chunks.Should().Be(1);
        _store.Points.Values.Single().Chunk.Source.Should().Be("good.md");
    }

    [Fact]
    public async Task Catalog_extraction_uses_vision_text_for_diagram_pages()
    {
        WritePdf("datasheets/fc/sheet.pdf", "", "");
        var extractor = new RecordingExtractor();

        await Pipeline(extractor).RunAsync(Options(_root), CancellationToken.None);

        extractor.Calls.Should().Be(1);
        extractor.LastUser.Should().Contain("PAD TX2 RX2 4V5");
        _visionCalls.Should().Be(2, "pages are described once and reused for extraction");
    }

    [Fact]
    public async Task Catalog_extraction_is_skipped_when_folder_has_no_text()
    {
        Write("datasheets/empty/notes.md", "   \n  ");
        var extractor = new RecordingExtractor();

        var summary = await Pipeline(extractor).RunAsync(Options(_root), CancellationToken.None);

        extractor.Calls.Should().Be(0);
        summary.CatalogWritten.Should().Be(0);
        File.Exists(Path.Combine(_root, "catalog", "empty.json")).Should().BeFalse();
    }

    /// <summary>Stands in for the Claude call behind <see cref="SpecExtractor"/>; the user message carries the component id and text.</summary>
    private sealed class RecordingExtractor
    {
        public int Calls;
        public string? LastUser;

        public SpecExtractor Extractor => new((_, user, _, _) =>
        {
            Calls++;
            LastUser = user;
            return Task.FromResult("""{"name":"Extracted","type":"FlightController"}""");
        });
    }

    [Fact]
    public async Task Second_run_without_changes_does_not_embed_again()
    {
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);
        var embedded = _embedder.Inputs.Count;

        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        _embedder.Inputs.Should().HaveCount(embedded);
        summary.Unchanged.Should().Be(1);
        summary.Chunks.Should().Be(1);
        _store.Points.Should().ContainSingle();
    }

    [Fact]
    public async Task Changed_document_is_embedded_again()
    {
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);
        Write("guides/a.md", "# ELRS\n\n900 MHz goes much further than 2.4 GHz.");

        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        summary.Unchanged.Should().Be(0);
        _embedder.Inputs.Last().Should().Contain("much further");
        _store.Points.Values.Single().Chunk.Text.Should().Contain("much further");
    }

    [Fact]
    public async Task Force_embed_embeds_unchanged_documents_again()
    {
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);
        var embedded = _embedder.Inputs.Count;

        var summary = await Pipeline().RunAsync(Options(_root) with { ForceEmbed = true }, CancellationToken.None);

        summary.Unchanged.Should().Be(0);
        _embedder.Inputs.Should().HaveCount(embedded * 2);
    }

    [Fact]
    public void Content_hash_changes_with_the_page_or_type_not_only_the_text()
    {
        var chunk = new DocChunk("TX2 RX2", "f405.pdf", 3, 0, DocType.Datasheet, "matek-f405-wte");

        var hashes = new[]
        {
            IngestPipeline.ContentHash([chunk]),
            IngestPipeline.ContentHash([chunk with { Page = 4 }]),
            IngestPipeline.ContentHash([chunk with { DocType = DocType.Diagram }]),
            IngestPipeline.ContentHash([chunk with { Text = "TX5 RX5" }]),
            IngestPipeline.ContentHash([chunk with { Heading = "Wiring > GPS" }]),
            IngestPipeline.ContentHash([chunk with { Parent = "whole section" }]),
        };

        hashes.Should().OnlyHaveUniqueItems();
        IngestPipeline.ContentHash([chunk]).Should().Be(hashes[0]);
    }
}
