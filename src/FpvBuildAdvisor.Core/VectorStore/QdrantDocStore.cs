using FpvBuildAdvisor.Core.Ingest;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace FpvBuildAdvisor.Core.VectorStore;

public sealed class QdrantDocStore(QdrantOptions options) : IDocStore
{
    private const string TextKey = "text", SourceKey = "source", PageKey = "page", ChunkIndexKey = "chunkIndex",
        DocTypeKey = "docType", ComponentIdKey = "componentId";

    private readonly QdrantClient _client = new(options.Host, options.Port);

    public async Task EnsureCollectionAsync(CancellationToken ct)
    {
        if (await _client.CollectionExistsAsync(options.Collection, ct))
        {
            var info = await _client.GetCollectionInfoAsync(options.Collection, ct);
            var existing = (int)info.Config.Params.VectorsConfig.Params.Size;
            if (existing != options.VectorSize)
                throw new InvalidOperationException(
                    $"Collection '{options.Collection}' has vector size {existing} but configured size is {options.VectorSize}. Drop the collection or change the embedding model.");
            return;
        }

        await _client.CreateCollectionAsync(options.Collection,
            new VectorParams { Size = (ulong)options.VectorSize, Distance = Distance.Cosine }, cancellationToken: ct);
        await _client.CreatePayloadIndexAsync(options.Collection, DocTypeKey, PayloadSchemaType.Keyword, cancellationToken: ct);
        await _client.CreatePayloadIndexAsync(options.Collection, ComponentIdKey, PayloadSchemaType.Keyword, cancellationToken: ct);
        await _client.CreatePayloadIndexAsync(options.Collection, SourceKey, PayloadSchemaType.Keyword, cancellationToken: ct);
    }

    public async Task UpsertAsync(IReadOnlyList<DocChunk> chunks, IReadOnlyList<float[]> vectors, CancellationToken ct)
    {
        if (chunks.Count != vectors.Count) throw new ArgumentException("chunks and vectors must have the same length");
        if (chunks.Count == 0) return;

        var points = chunks.Zip(vectors, (chunk, vector) =>
        {
            var point = new PointStruct { Id = PointId(chunk), Vectors = vector };
            point.Payload[TextKey] = chunk.Text;
            point.Payload[SourceKey] = chunk.Source;
            point.Payload[PageKey] = chunk.Page is { } p ? p : new Value { NullValue = NullValue.NullValue };
            point.Payload[ChunkIndexKey] = chunk.ChunkIndex;
            point.Payload[DocTypeKey] = DocTypeName(chunk.DocType);
            point.Payload[ComponentIdKey] = chunk.ComponentId is { } c ? c : new Value { NullValue = NullValue.NullValue };
            return point;
        }).ToList();

        await _client.UpsertAsync(options.Collection, points, cancellationToken: ct);
    }

    public async Task DeleteDocumentAsync(string source, string? componentId, CancellationToken ct)
    {
        Filter filter = Conditions.MatchKeyword(SourceKey, source);
        filter &= componentId is { } cid ? Conditions.MatchKeyword(ComponentIdKey, cid) : Conditions.IsNull(ComponentIdKey);
        await _client.DeleteAsync(options.Collection, filter, cancellationToken: ct);
    }

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(float[] query, DocType? docType, string? componentId, int topK, CancellationToken ct)
    {
        Filter? filter = null;
        if (docType is { } dt) filter = Conditions.MatchKeyword(DocTypeKey, DocTypeName(dt));
        if (componentId is { } cid)
        {
            Filter byComponent = Conditions.MatchKeyword(ComponentIdKey, cid);
            filter = filter is null ? byComponent : filter & byComponent;
        }

        var points = await _client.QueryAsync(options.Collection, query: query, filter: filter, limit: (ulong)topK, cancellationToken: ct);
        return points.Select(p => new SearchHit(ToChunk(p.Payload), p.Score)).ToList();
    }

    public async Task<ulong> CountAsync(CancellationToken ct) =>
        await _client.CountAsync(options.Collection, exact: true, cancellationToken: ct);

    public static Guid PointId(DocChunk chunk) => DeterministicGuid.FromString($"{chunk.ComponentId}/{chunk.Source}#{chunk.ChunkIndex}");

    private static string DocTypeName(DocType type) => type.ToString().ToLowerInvariant();

    private static DocChunk ToChunk(IDictionary<string, Value> payload) => new(
        Text: payload[TextKey].StringValue,
        Source: payload[SourceKey].StringValue,
        Page: payload.TryGetValue(PageKey, out var page) && page.KindCase == Value.KindOneofCase.IntegerValue ? (int)page.IntegerValue : null,
        ChunkIndex: (int)payload[ChunkIndexKey].IntegerValue,
        DocType: Enum.Parse<DocType>(payload[DocTypeKey].StringValue, ignoreCase: true),
        ComponentId: payload.TryGetValue(ComponentIdKey, out var cid) && cid.KindCase == Value.KindOneofCase.StringValue ? cid.StringValue : null);
}
