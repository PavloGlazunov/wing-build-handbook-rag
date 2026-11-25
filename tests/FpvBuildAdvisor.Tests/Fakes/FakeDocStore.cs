using FpvBuildAdvisor.Core.Ingest;
using FpvBuildAdvisor.Core.VectorStore;

namespace FpvBuildAdvisor.Tests.Fakes;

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

    public Task UpsertAsync(IReadOnlyList<DocChunk> chunks, IReadOnlyList<float[]> vectors, CancellationToken ct)
    {
        for (var i = 0; i < chunks.Count; i++) Points[QdrantDocStore.PointId(chunks[i])] = (chunks[i], vectors[i]);
        return Task.CompletedTask;
    }

    public Task DeleteDocumentAsync(string source, string? componentId, CancellationToken ct)
    {
        foreach (var id in Points.Where(p => p.Value.Chunk.Source == source && p.Value.Chunk.ComponentId == componentId).Select(p => p.Key).ToList())
            Points.Remove(id);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SearchHit>> SearchAsync(float[] query, DocType? docType, string? componentId, int topK, CancellationToken ct)
    {
        IReadOnlyList<SearchHit> hits = Points.Values
            .Where(p => docType is null || p.Chunk.DocType == docType)
            .Where(p => componentId is null || p.Chunk.ComponentId == componentId)
            .Take(topK)
            .Select(p => new SearchHit(p.Chunk, 1f))
            .ToList();
        return Task.FromResult(hits);
    }

    public Task<ulong> CountAsync(CancellationToken ct) => Task.FromResult((ulong)Points.Count);
}
