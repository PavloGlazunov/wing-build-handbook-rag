using WingBuildHandbook.Core.Ingest;

namespace WingBuildHandbook.Core.VectorStore;

public interface IDocStore
{
    Task EnsureCollectionAsync(CancellationToken ct);

    /// <summary>Stores chunks with their vectors; <paramref name="contentHash"/> marks the document version they came from.</summary>
    Task UpsertAsync(IReadOnlyList<DocChunk> chunks, IReadOnlyList<float[]> vectors, CancellationToken ct, string? contentHash = null);

    /// <summary>Removes every chunk of one document, so re-ingesting a shorter version leaves no stale chunks.</summary>
    Task DeleteDocumentAsync(string source, string? componentId, CancellationToken ct);

    /// <summary>The content hash stored with a document's chunks, or null when the document is absent or was stored without one.</summary>
    Task<string?> GetDocumentHashAsync(string source, string? componentId, CancellationToken ct);

    Task<IReadOnlyList<SearchHit>> SearchAsync(SearchQuery query, CancellationToken ct);
    Task<ulong> CountAsync(CancellationToken ct);
}
