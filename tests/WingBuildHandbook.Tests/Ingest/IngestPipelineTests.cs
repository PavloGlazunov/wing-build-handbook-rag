using FluentAssertions;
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

    private IngestPipeline Pipeline(RecordingExtractor? extractor = null, bool withSemanticChunker = true)
    {
        var layout = new DataLayout(_root);
        var describer = new DiagramDescriber(layout.CacheDir, (_, _) =>
        {
            _visionCalls++;
            return Task.FromResult("PAD TX2 RX2 4V5");
        });
        return new IngestPipeline(layout, new TextChunker(), describer, _embedder, _store, extractor?.Extractor,
            semanticChunker: withSemanticChunker ? new SemanticChunker(_embedder) : null);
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
    public async Task RunAsync_MarkdownGuide_StoresChunksWithGuideDocType()
    {
        // Arrange
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");

        // Act
        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
        summary.Documents.Should().Be(1);
        summary.Chunks.Should().Be(1);
        var chunk = _store.Points.Values.Should().ContainSingle().Subject.Chunk;
        chunk.DocType.Should().Be(DocType.Guide);
        chunk.ComponentId.Should().BeNull();
        chunk.Source.Should().Be("a.md");
        _store.EnsureCalls.Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_TablesOption_StoresRuledTableAsMarkdown()
    {
        // Arrange
        var path = Path.Combine(_root, "datasheets", "Matek F405 WTE", "sheet.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, DocumentLoaderTests.BuildTablePdf());

        // Act
        await Pipeline().RunAsync(Options(_root) with { Tables = true }, CancellationToken.None);

        // Assert
        _store.Points.Values.Select(p => p.Chunk.Text).Should().ContainSingle().Which.Should().Contain("| S1 | PA8 |");
    }

    [Fact]
    public async Task RunAsync_TablesWithSemanticChunking_IsRefusedBeforeAnyWork()
    {
        // Arrange: the semantic chunker cuts at sentence ends, so it would split table rows from their header
        var pipeline = Pipeline();

        // Act
        var act = () => pipeline.RunAsync(Options(_root) with { Tables = true, Chunking = ChunkingStrategy.Semantic }, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*tables*semantic*");
    }

    [Fact]
    public async Task RunAsync_WithoutTablesOption_ReadsTheSamePdfAsPlainText()
    {
        // Arrange
        var path = Path.Combine(_root, "datasheets", "Matek F405 WTE", "sheet.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, DocumentLoaderTests.BuildTablePdf());

        // Act
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
        _store.Points.Values.Select(p => p.Chunk.Text).Should().ContainSingle().Which.Should().NotContain("|");
    }

    [Fact]
    public async Task RunAsync_DatasheetFolder_ChunksCarryComponentId()
    {
        // Arrange
        Write("datasheets/Matek F405 WTE/x.md", "UART2 on pads TX2/RX2.");

        // Act
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
        var chunk = _store.Points.Values.Single().Chunk;
        chunk.ComponentId.Should().Be("matek-f405-wte");
        chunk.DocType.Should().Be(DocType.Datasheet);
    }

    [Fact]
    public async Task RunAsync_DatasheetWithHeadings_EmbedsContextHeaderButStoresRawText()
    {
        // Arrange
        Write("datasheets/Matek F405 WTE/x.md", "# Wiring\n\n## GPS\n\nGPS pads TX5 RX5");

        // Act
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
        _embedder.Inputs.Should().ContainSingle().Which.Should()
            .StartWith("Component: matek-f405-wte\nSection: Wiring > GPS\n\n").And.EndWith("GPS pads TX5 RX5");
        _store.Points.Values.Single().Chunk.Text.Should().NotContain("Component:");
    }

    [Fact]
    public async Task RunAsync_SemanticChunkingOption_CutsWithSemanticChunker()
    {
        // Arrange
        Write("guides/a.md", "# Wiring\n\n## GPS\n\nGPS pads TX5 RX5.\n\n## VTX\n\nVTX pads 9V VID G.");

        // Act
        await Pipeline().RunAsync(Options(_root) with { Chunking = ChunkingStrategy.Semantic }, CancellationToken.None);

        // Assert
        _store.Points.Values.Select(p => p.Chunk).OrderBy(c => c.ChunkIndex).Select(c => c.Heading)
            .Should().Equal("Wiring > GPS", "Wiring > VTX");
        _embedder.Inputs.Should().Contain(i => i.StartsWith("## GPS") || i.Contains("GPS pads"), "units are embedded to find the cuts");
    }

    [Fact]
    public async Task RunAsync_SemanticChunkingWithoutChunker_FailsBeforeAnyWork()
    {
        // Arrange
        Write("guides/a.md", "# Wiring\n\nGPS pads TX5 RX5.");
        var pipeline = Pipeline(withSemanticChunker: false);

        // Act
        var act = () => pipeline.RunAsync(Options(_root) with { Chunking = ChunkingStrategy.Semantic }, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*SemanticChunker*");
        _store.EnsureCalls.Should().Be(0);
        _visionCalls.Should().Be(0);
    }

    [Fact]
    public async Task RunAsync_SmallToBigOption_EmbedsSmallPiecesAndStoresParentText()
    {
        // Arrange
        var paragraphs = Enumerable.Range(0, 6).Select(i => $"Paragraph {i} " + new string((char)('a' + i), 500));
        Write("guides/a.md", string.Join("\n\n", paragraphs));

        // Act
        await Pipeline().RunAsync(Options(_root) with { Chunking = ChunkingStrategy.SmallToBig, ChildChars = 1200 }, CancellationToken.None);

        // Assert
        var chunks = _store.Points.Values.Select(p => p.Chunk).OrderBy(c => c.ChunkIndex).ToList();
        chunks.Should().HaveCountGreaterThan(2);
        chunks.Should().AllSatisfy(c => c.Text.Length.Should().BeLessThanOrEqualTo(1200));
        chunks.Count(c => c.Parent is not null).Should().BeGreaterThan(1);
        chunks.Where(c => c.Parent is not null).Should().AllSatisfy(c => c.Parent.Should().Contain(c.Text).And.NotBe(c.Text));
        chunks.Select(c => c.ChunkIndex).Should().Equal(Enumerable.Range(0, chunks.Count));
        _embedder.Inputs.Should().AllSatisfy(i => i.Length.Should().BeLessThan(1400), "only the small pieces are embedded");
    }

    [Fact]
    public async Task RunAsync_SmallToBigOptionWithShortGuide_KeepsChunkWithoutParent()
    {
        // Arrange
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");

        // Act
        await Pipeline().RunAsync(Options(_root) with { Chunking = ChunkingStrategy.SmallToBig }, CancellationToken.None);

        // Assert
        _store.Points.Values.Single().Chunk.Parent.Should().BeNull();
    }

    [Fact]
    public async Task RunAsync_PdfPageBelowTextThreshold_GoesToVision()
    {
        // Arrange
        WritePdf("datasheets/fc/sheet.pdf", "A", string.Join(" ", Enumerable.Repeat("UART pad description", 10)));

        // Act
        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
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
    public async Task RunAsync_ShorterDocumentOnReingest_RemovesStaleChunks()
    {
        // Arrange
        var paragraph = new string('x', 3000);
        Write("guides/setup.md", string.Join("\n\n", paragraph, paragraph, paragraph));
        Write("guides/other.md", "Other guide");
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);
        _store.Points.Values.Count(p => p.Chunk.Source == "setup.md").Should().BeGreaterThan(1);

        Write("guides/setup.md", "Short now");

        // Act
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
        _store.Points.Values.Where(p => p.Chunk.Source == "setup.md").Should().ContainSingle()
            .Which.Chunk.Text.Should().Contain("Short now");
        _store.Points.Values.Should().ContainSingle(p => p.Chunk.Source == "other.md");
    }

    [Fact]
    public async Task RunAsync_VisionAllOption_DescribesDatasheetPagesButNotGuidePages()
    {
        // Arrange
        var text = string.Join(" ", Enumerable.Repeat("UART pad description", 10));
        WritePdf("datasheets/fc/sheet.pdf", text, text);
        WritePdf("guides/setup.pdf", text, text, text);

        // Act
        var summary = await Pipeline().RunAsync(new IngestOptions(_root, ForceCatalog: false, VisionAll: true), CancellationToken.None);

        // Assert
        _visionCalls.Should().Be(2);
        summary.VisionPages.Should().Be(2);
        _store.Points.Values.Select(p => p.Chunk).Where(c => c.Source == "setup.pdf")
            .Should().OnlyContain(c => c.DocType == DocType.Guide);
    }

    [Fact]
    public async Task RunAsync_FullyBlankPdf_RoutesEveryPageToVisionAndReports()
    {
        // Arrange
        WritePdf("datasheets/fc/blank.pdf", "", "", "");

        // Act
        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
        summary.VisionPages.Should().Be(3);
        _store.Points.Values.Should().HaveCount(3).And.AllSatisfy(p => p.Chunk.DocType.Should().Be(DocType.Diagram));
    }

    [Fact]
    public async Task RunAsync_RunTwice_UpsertsSameIds()
    {
        // Arrange
        Write("guides/a.md", "one");
        Write("datasheets/fc/b.md", "two");
        var pipeline = Pipeline();

        // Act
        await pipeline.RunAsync(Options(_root), CancellationToken.None);
        var first = _store.Points.Count;
        await pipeline.RunAsync(Options(_root), CancellationToken.None);

        // Assert
        _store.Points.Count.Should().Be(first).And.Be(2);
    }

    [Fact]
    public async Task RunAsync_ExistingCatalogJson_IsWrittenOnlyWhenMissingUnlessForced()
    {
        // Arrange
        Write("datasheets/Matek F405 WTE/x.md", "spec text");
        var catalogFile = Path.Combine(_root, "catalog", "matek-f405-wte.json");
        var extractor = new RecordingExtractor();

        // Act
        var s1 = await Pipeline(extractor).RunAsync(Options(_root), CancellationToken.None);
        File.WriteAllText(catalogFile, "{\"edited\":true}");
        var s2 = await Pipeline(extractor).RunAsync(Options(_root), CancellationToken.None);
        var s3 = await Pipeline(extractor).RunAsync(Options(_root, force: true), CancellationToken.None);

        // Assert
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
    public async Task RunAsync_CorruptPdf_ReportsFailureAndIngestsTheRest()
    {
        // Arrange
        Write("guides/good.md", "fine text");
        var corrupt = Path.Combine(_root, "guides", "broken.pdf");
        File.WriteAllBytes(corrupt, [1, 2, 3, 4, 5]);

        // Act
        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
        summary.Documents.Should().Be(2);
        summary.Failed.Should().Be(1);
        summary.Chunks.Should().Be(1);
        _store.Points.Values.Single().Chunk.Source.Should().Be("good.md");
    }

    [Fact]
    public async Task RunAsync_BlankPdfPagesWithExtractor_UsesVisionTextForCatalogExtraction()
    {
        // Arrange
        WritePdf("datasheets/fc/sheet.pdf", "", "");
        var extractor = new RecordingExtractor();

        // Act
        await Pipeline(extractor).RunAsync(Options(_root), CancellationToken.None);

        // Assert
        extractor.Calls.Should().Be(1);
        extractor.LastUser.Should().Contain("PAD TX2 RX2 4V5");
        _visionCalls.Should().Be(2, "pages are described once and reused for extraction");
    }

    [Fact]
    public async Task RunAsync_FolderWithoutText_SkipsCatalogExtraction()
    {
        // Arrange
        Write("datasheets/empty/notes.md", "   \n  ");
        var extractor = new RecordingExtractor();

        // Act
        var summary = await Pipeline(extractor).RunAsync(Options(_root), CancellationToken.None);

        // Assert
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
    public async Task RunAsync_UnchangedDocument_DoesNotEmbedAgain()
    {
        // Arrange
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);
        var embedded = _embedder.Inputs.Count;

        // Act
        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
        _embedder.Inputs.Should().HaveCount(embedded);
        summary.Unchanged.Should().Be(1);
        summary.Chunks.Should().Be(1);
        _store.Points.Should().ContainSingle();
    }

    [Fact]
    public async Task RunAsync_ChangedDocument_EmbedsAgain()
    {
        // Arrange
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);
        Write("guides/a.md", "# ELRS\n\n900 MHz goes much further than 2.4 GHz.");

        // Act
        var summary = await Pipeline().RunAsync(Options(_root), CancellationToken.None);

        // Assert
        summary.Unchanged.Should().Be(0);
        _embedder.Inputs.Last().Should().Contain("much further");
        _store.Points.Values.Single().Chunk.Text.Should().Contain("much further");
    }

    [Fact]
    public async Task RunAsync_ForceEmbedOption_EmbedsUnchangedDocumentsAgain()
    {
        // Arrange
        Write("guides/a.md", "# ELRS\n\n900 MHz goes further than 2.4 GHz.");
        await Pipeline().RunAsync(Options(_root), CancellationToken.None);
        var embedded = _embedder.Inputs.Count;

        // Act
        var summary = await Pipeline().RunAsync(Options(_root) with { ForceEmbed = true }, CancellationToken.None);

        // Assert
        summary.Unchanged.Should().Be(0);
        _embedder.Inputs.Should().HaveCount(embedded * 2);
    }

    [Fact]
    public void ContentHash_ChunksDifferingInPageTypeOrText_ReturnsDifferentHashes()
    {
        // Arrange
        var chunk = new DocChunk("TX2 RX2", "f405.pdf", 3, 0, DocType.Datasheet, "matek-f405-wte");

        // Act
        var hashes = new[]
        {
            IngestPipeline.ContentHash([chunk]),
            IngestPipeline.ContentHash([chunk with { Page = 4 }]),
            IngestPipeline.ContentHash([chunk with { DocType = DocType.Diagram }]),
            IngestPipeline.ContentHash([chunk with { Text = "TX5 RX5" }]),
            IngestPipeline.ContentHash([chunk with { Heading = "Wiring > GPS" }]),
            IngestPipeline.ContentHash([chunk with { Parent = "whole section" }]),
        };
        var repeatedHash = IngestPipeline.ContentHash([chunk]);

        // Assert
        hashes.Should().OnlyHaveUniqueItems();
        repeatedHash.Should().Be(hashes[0]);
    }
}
