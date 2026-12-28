using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Core.Ingest;

/// <summary>
/// data/ → chunks → embeddings → vector store, plus catalog JSON extraction for datasheet folders.
/// Idempotent: point ids are deterministic, a document whose chunks match the stored content hash is not embedded again,
/// and catalog files are only written when missing (or forced).
/// One failing document is logged and counted; the rest of the run continues.
/// </summary>
public sealed class IngestPipeline(
    DataLayout layout,
    TextChunker chunker,
    DiagramDescriber describer,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IDocStore store,
    SpecExtractor? specExtractor = null,
    ILogger? logger = null,
    SemanticChunker? semanticChunker = null)
{
    /// <summary>Datasheet text handed to the spec extractor is cut here to bound cost.</summary>
    public const int MaxExtractionChars = 30_000;

    private readonly ILogger _log = logger ?? NullLogger.Instance;

    public async Task<IngestSummary> RunAsync(IngestOptions options, CancellationToken ct)
    {
        // Checked first: per document this would only fail after the vision calls were paid for.
        if (options.Chunking == ChunkingStrategy.Semantic && semanticChunker is null)
            throw new InvalidOperationException("Semantic chunking needs a SemanticChunker.");
        if (options.Tables && options.Chunking == ChunkingStrategy.Semantic)
            throw new InvalidOperationException("Reading tables does not work with semantic chunking: it cuts at sentence ends, inside table rows. Use structural or small-to-big.");

        await store.EnsureCollectionAsync(ct);

        int documents = 0, chunks = 0, visionPages = 0, failed = 0, unchanged = 0;
        // Resolved (vision-described) text per component, reused for catalog extraction.
        var componentText = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (path, docType, componentId) in layout.EnumerateDocuments())
        {
            ct.ThrowIfCancellationRequested();
            documents++;
            try
            {
                var (chunkCount, vision, text, same) = await IngestDocumentAsync(path, docType, componentId, options, ct);
                chunks += chunkCount;
                visionPages += vision;
                if (same) unchanged++;
                if (componentId is not null)
                {
                    if (!componentText.TryGetValue(componentId, out var list)) componentText[componentId] = list = [];
                    list.Add(text);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failed++;
                _log.LogError(e, "Failed to ingest {Path}", path);
            }
        }

        var catalogWritten = specExtractor is null ? 0 : await ExtractCatalogAsync(specExtractor, componentText, options.ForceCatalog, ct);
        return new IngestSummary(documents, chunks, visionPages, catalogWritten, failed, unchanged);
    }

    private sealed record DocumentResult(int Chunks, int VisionPages, string Text, bool Unchanged);

    private async Task<DocumentResult> IngestDocumentAsync(
        string path, DocType docType, string? componentId, IngestOptions options, CancellationToken ct)
    {
        var doc = DocumentLoader.Load(path, docType, componentId, tables: options.Tables);
        var (pages, diagramPages) = await ResolveDiagramPagesAsync(doc, options.VisionAll, ct);
        var text = string.Join("\n\n", pages.Select(p => p.Text));

        var source = Path.GetFileName(path);
        var cut = options.Chunking switch
        {
            ChunkingStrategy.Semantic => await (semanticChunker ?? throw new InvalidOperationException("Semantic chunking needs a SemanticChunker."))
                .ChunkAsync(pages, options.SemanticPercentile, ct),
            ChunkingStrategy.SmallToBig => SplitIntoChildren(chunker.Chunk(pages), options.ChildChars),
            _ => chunker.Chunk(pages),
        };
        var docChunks = cut
            .Where(c => !string.IsNullOrWhiteSpace(c.Text))
            .Select(c => new DocChunk(
                c.Text, source, c.Page, c.Index,
                c.Page is { } p && diagramPages.Contains(p) ? DocType.Diagram : docType,
                componentId, c.Heading, c.Parent))
            .ToList();

        // Same chunks as the stored version: embedding them again would cost Vertex calls and change nothing.
        var hash = ContentHash(docChunks);
        if (!options.ForceEmbed && docChunks.Count > 0 && await store.GetDocumentHashAsync(source, componentId, ct) == hash)
        {
            _log.LogInformation("Unchanged {Source}: {Chunks} chunks kept", source, docChunks.Count);
            return new DocumentResult(docChunks.Count, diagramPages.Count, text, Unchanged: true);
        }

        // Embed first so a failed embedding call leaves the previous version of the document searchable.
        var vectors = docChunks.Count > 0
            ? await embedder.EmbedDocumentsAsync(docChunks.Select(ChunkHeader.EmbedText).ToList(), ct)
            : [];
        await store.DeleteDocumentAsync(source, componentId, ct);
        await store.UpsertAsync(docChunks, vectors, ct, hash);

        _log.LogInformation("Ingested {Source}: {Chunks} chunks, {Vision} vision pages", source, docChunks.Count, diagramPages.Count);
        return new DocumentResult(docChunks.Count, diagramPages.Count, text, Unchanged: false);
    }

    /// <summary>
    /// Small-to-big: each parent chunk is cut into pieces of about <paramref name="childChars"/> (no overlap) that are embedded
    /// alone and remember the parent's text. A parent that fits in one piece is kept as it is, so it stores no copy of itself.
    /// </summary>
    private static List<ChunkText> SplitIntoChildren(IReadOnlyList<ChunkText> parents, int childChars)
    {
        var splitter = new TextChunker(childChars, overlapChars: 0);
        List<ChunkText> result = [];
        foreach (var parent in parents)
        {
            var children = splitter.Chunk([new PageText(parent.Page, parent.Text)]);
            if (children.Count <= 1)
            {
                result.Add(parent with { Index = result.Count });
                continue;
            }
            foreach (var child in children)
                result.Add(new ChunkText(child.Text, parent.Page, result.Count, parent.Heading, parent.Text));
        }
        return result;
    }

    /// <summary>
    /// SHA-256 over everything stored per chunk plus the text that gets embedded, so a changed text, page, type, chunking
    /// or header format, or a new <see cref="SparseEncoder.Version"/>, gives a new hash (and a re-embed on the next ingest, no <c>--force-embed</c> needed).
    /// </summary>
    public static string ContentHash(IReadOnlyList<DocChunk> chunks)
    {
        var builder = new System.Text.StringBuilder(SparseEncoder.Version).Append('\u001e');
        foreach (var c in chunks)
            builder.Append(c.ChunkIndex).Append('|').Append(c.Page).Append('|').Append(c.DocType).Append('|').Append(ChunkHeader.EmbedText(c)).Append('|').Append(c.Parent).Append('\u001e');
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private async Task<(IReadOnlyList<PageText> Pages, HashSet<int> DiagramPages)> ResolveDiagramPagesAsync(
        LoadedDocument doc, bool visionAll, CancellationToken ct)
    {
        HashSet<int> diagramPages = [];
        if (!doc.Path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return (doc.Pages, diagramPages);

        // --vision-all targets datasheets: their pinout diagrams carry enough label text to pass the
        // text threshold yet read as noise. Guides are prose, so vision there only costs money.
        var forceVision = visionAll && doc.DocType == DocType.Datasheet;
        var pages = new List<PageText>(doc.Pages.Count);
        foreach (var page in doc.Pages)
        {
            if (page.Page is { } number && (forceVision || DiagramDescriber.IsDiagramPage(page.Text)))
            {
                var described = await describer.DescribeAsync(doc.Path, number, ct);
                pages.Add(page with { Text = described });
                diagramPages.Add(number);
            }
            else
            {
                pages.Add(page);
            }
        }
        return (pages, diagramPages);
    }

    private async Task<int> ExtractCatalogAsync(SpecExtractor extractor, Dictionary<string, List<string>> componentText, bool force, CancellationToken ct)
    {
        Directory.CreateDirectory(layout.CatalogDir);
        var written = 0;
        foreach (var (componentId, texts) in componentText)
        {
            var target = Path.Combine(layout.CatalogDir, componentId + ".json");
            if (File.Exists(target) && !force) continue;

            var text = string.Join("\n\n", texts).Trim();
            if (text.Length == 0)
            {
                _log.LogWarning("No text for {ComponentId}; catalog extraction skipped", componentId);
                continue;
            }
            if (text.Length > MaxExtractionChars) text = text[..MaxExtractionChars];

            try
            {
                var json = await extractor.ExtractJsonAsync(componentId, text, ct);
                await AtomicFile.WriteAllTextAsync(target, json, ct);
                written++;
                _log.LogInformation("Catalog written: {Target}", target);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _log.LogError(e, "Catalog extraction failed for {ComponentId}", componentId);
            }
        }
        return written;
    }
}
