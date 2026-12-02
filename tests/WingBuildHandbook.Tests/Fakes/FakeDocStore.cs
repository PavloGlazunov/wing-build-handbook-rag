using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.Fakes;

/// <summary>In-memory IDocStore keyed by the same deterministic point id Qdrant uses.</summary>
public sealed class FakeDocStore : IDocStore
{
    public Dictionary<Guid, (DocChunk Chunk, float[] Vector)> Points { get; } = [];
    public int EnsureCalls { get; private set; }

    public Task EnsureCollectionAsync(CancellationToken ct)
    {
        EnsureCalls++;
        return Task.CompletedTask;
    }

    /// <summary>Content hash per document, as stored with its chunks.</summary>
    public Dictionary<(string Source, string? ComponentId), string> Hashes { get; } = [];

    public Task UpsertAsync(IReadOnlyList<DocChunk> chunks, IReadOnlyList<float[]> vectors, CancellationToken ct, string? contentHash = null)
    {
        for (var i = 0; i < chunks.Count; i++) Points[chunks[i].PointId()] = (chunks[i], vectors[i]);
        if (contentHash is not null)
            foreach (var chunk in chunks) Hashes[(chunk.Source, chunk.ComponentId)] = contentHash;
        return Task.CompletedTask;
    }

    public Task DeleteDocumentAsync(string source, string? componentId, CancellationToken ct)
    {
        foreach (var id in Points.Where(p => p.Value.Chunk.Source == source && p.Value.Chunk.ComponentId == componentId).Select(p => p.Key).ToList())
            Points.Remove(id);
        Hashes.Remove((source, componentId));
        return Task.CompletedTask;
    }

    public Task<string?> GetDocumentHashAsync(string source, string? componentId, CancellationToken ct) =>
        Task.FromResult(Hashes.GetValueOrDefault((source, componentId)));

    /// <summary>When set, <see cref="SearchAsync"/> throws it, as an unreachable store would.</summary>
    public Exception? SearchFailure { get; set; }

    public Task<IReadOnlyList<SearchHit>> SearchAsync(SearchQuery query, CancellationToken ct)
    {
        if (SearchFailure is not null) throw SearchFailure;
        IReadOnlyList<SearchHit> hits = Points.Values
            .Where(p => query.DocType is null || p.Chunk.DocType == query.DocType)
            .Where(p => query.ComponentId is null || p.Chunk.ComponentId == query.ComponentId)
            .Take(query.TopK)
            .Select(p => new SearchHit(p.Chunk, 1f))
            .ToList();
        return Task.FromResult(hits);
    }

    public Task<ulong> CountAsync(CancellationToken ct) => Task.FromResult((ulong)Points.Count);
}
