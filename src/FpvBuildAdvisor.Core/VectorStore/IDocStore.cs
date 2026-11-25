using FpvBuildAdvisor.Core.Ingest;

namespace FpvBuildAdvisor.Core.VectorStore;

public interface IDocStore
{
    Task EnsureCollectionAsync(CancellationToken ct);
    Task UpsertAsync(IReadOnlyList<DocChunk> chunks, IReadOnlyList<float[]> vectors, CancellationToken ct);
    Task<IReadOnlyList<SearchHit>> SearchAsync(float[] query, DocType? docType, string? componentId, int topK, CancellationToken ct);
    Task<ulong> CountAsync(CancellationToken ct);
}
