using Microsoft.Extensions.Logging;
using Qdrant.Client;
using Qdrant.Client.Grpc;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Infrastructure.VectorStore;

public sealed class QdrantDocStore(QdrantOptions options, ILogger? logger = null, TimeSpan? retryDelay = null) : IDocStore
{
    private const string TextKey = "text", SourceKey = "source", PageKey = "page", ChunkIndexKey = "chunkIndex",
        DocTypeKey = "docType", ComponentIdKey = "componentId", ContentHashKey = "contentHash", ParentTextKey = "parentText";

    /// <summary>Named vectors: embeddings under "dense", term weights under "sparse" (IDF applied by Qdrant).</summary>
    private const string DenseVector = "dense", SparseVectorName = "sparse";

    /// <summary>Each side of a hybrid query fetches this many times topK candidates before fusion.</summary>
    private const int PrefetchFactor = 4, MinPrefetch = 20;

    /// <summary>A small-to-big index returns small chunks that collapse into fewer parents, so more are fetched than asked for.</summary>
    private const int ParentFetchFactor = 4;

    private readonly QdrantClient _client = new(options.Host, options.Port);

    /// <summary>Runs a call that is safe to repeat (a read, or a write with fixed ids) again when Qdrant is busy or restarting.</summary>
    private Task<T> Retry<T>(Func<Task<T>> call, CancellationToken ct) =>
        QdrantRetry.RunAsync(call, retryDelay ?? QdrantRetry.DefaultDelay, logger, ct);

    private Task Retry(Func<Task> call, CancellationToken ct) =>
        QdrantRetry.RunAsync(call, retryDelay ?? QdrantRetry.DefaultDelay, logger, ct);

    public async Task EnsureCollectionAsync(CancellationToken ct)
    {
        if (await Retry(() => _client.CollectionExistsAsync(options.Collection, ct), ct))
        {
            var info = await Retry(() => _client.GetCollectionInfoAsync(options.Collection, ct), ct);
            var vectors = info.Config.Params.VectorsConfig;
            if (vectors.ConfigCase != VectorsConfig.ConfigOneofCase.ParamsMap || !vectors.ParamsMap.Map.ContainsKey(DenseVector))
                throw new AdvisorConfigurationException(
                    $"Collection '{options.Collection}' uses the old single-vector layout. Use a new collection name (Qdrant:Collection) and re-ingest; vision descriptions come from the cache.");
            var existing = (int)vectors.ParamsMap.Map[DenseVector].Size;
            if (existing != options.VectorSize)
                throw new AdvisorConfigurationException(
                    $"Collection '{options.Collection}' has vector size {existing} but configured size is {options.VectorSize}. Drop the collection or change the embedding model.");
            return;
        }

        await Retry(() => _client.CreateCollectionAsync(options.Collection,
            vectorsConfig: new VectorParamsMap { Map = { [DenseVector] = new VectorParams { Size = (ulong)options.VectorSize, Distance = Distance.Cosine } } },
            sparseVectorsConfig: new SparseVectorConfig { Map = { [SparseVectorName] = new SparseVectorParams { Modifier = Modifier.Idf } } },
            cancellationToken: ct), ct);
        foreach (var key in new[] { DocTypeKey, ComponentIdKey, SourceKey })
            await Retry(() => _client.CreatePayloadIndexAsync(options.Collection, key, PayloadSchemaType.Keyword, cancellationToken: ct), ct);
    }

    public async Task UpsertAsync(IReadOnlyList<DocChunk> chunks, IReadOnlyList<float[]> vectors, CancellationToken ct, string? contentHash = null)
    {
        if (chunks.Count != vectors.Count) throw new ArgumentException("chunks and vectors must have the same length");
        if (chunks.Count == 0) return;

        var points = chunks.Zip(vectors, (chunk, vector) =>
        {
            var sparse = SparseEncoder.Encode(chunk.Text);
            var point = new PointStruct
            {
                Id = chunk.PointId(),
                Vectors = new Dictionary<string, Vector>
                {
                    [DenseVector] = vector,
                    [SparseVectorName] = new Vector { Sparse = new Qdrant.Client.Grpc.SparseVector { Values = { sparse.Values }, Indices = { sparse.Indices } } },
                },
            };
            point.Payload[TextKey] = chunk.Text;
            point.Payload[SourceKey] = chunk.Source;
            point.Payload[PageKey] = chunk.Page is { } p ? p : new Value { NullValue = NullValue.NullValue };
            point.Payload[ChunkIndexKey] = chunk.ChunkIndex;
            point.Payload[DocTypeKey] = DocTypeName(chunk.DocType);
            point.Payload[ComponentIdKey] = chunk.ComponentId is { } c ? c : new Value { NullValue = NullValue.NullValue };
            if (chunk.Parent is { } parent) point.Payload[ParentTextKey] = parent;
            if (contentHash is not null) point.Payload[ContentHashKey] = contentHash;
            return point;
        }).ToList();

        await Retry(() => _client.UpsertAsync(options.Collection, points, cancellationToken: ct), ct);
    }

    public async Task DeleteDocumentAsync(string source, string? componentId, CancellationToken ct) =>
        await Retry(() => _client.DeleteAsync(options.Collection, DocumentFilter(source, componentId), cancellationToken: ct), ct);

    public async Task<string?> GetDocumentHashAsync(string source, string? componentId, CancellationToken ct)
    {
        var response = await Retry(() => _client.ScrollAsync(options.Collection, DocumentFilter(source, componentId), limit: 1,
            payloadSelector: new WithPayloadSelector { Include = new PayloadIncludeSelector { Fields = { ContentHashKey } } }, cancellationToken: ct), ct);
        return response.Result.FirstOrDefault()?.Payload.TryGetValue(ContentHashKey, out var hash) == true
               && hash.KindCase == Value.KindOneofCase.StringValue
            ? hash.StringValue
            : null;
    }

    private static Filter DocumentFilter(string source, string? componentId)
    {
        Filter filter = Conditions.MatchKeyword(SourceKey, source);
        filter &= componentId is { } cid ? Conditions.MatchKeyword(ComponentIdKey, cid) : Conditions.IsNull(ComponentIdKey);
        return filter;
    }

    /// <summary>A Qdrant RPC failure surfaces as <see cref="IOException"/>, so callers outside Infrastructure need no gRPC types.</summary>
    public async Task<IReadOnlyList<SearchHit>> SearchAsync(SearchQuery query, CancellationToken ct)
    {
        try
        {
            return await Retry(() => QueryAsync(query, ct), ct);
        }
        catch (Grpc.Core.RpcException e) when (e.StatusCode != Grpc.Core.StatusCode.Cancelled)
        {
            throw new IOException($"Qdrant search failed ({e.StatusCode}): {e.Status.Detail}", e);
        }
    }

    private async Task<IReadOnlyList<SearchHit>> QueryAsync(SearchQuery query, CancellationToken ct)
    {
        Filter? filter = null;
        if (query.DocType is { } dt) filter = Conditions.MatchKeyword(DocTypeKey, DocTypeName(dt));
        if (query.ComponentId is { } cid)
        {
            Filter byComponent = Conditions.MatchKeyword(ComponentIdKey, cid);
            filter = filter is null ? byComponent : filter & byComponent;
        }

        var sparse = SparseEncoder.Encode(query.SparseText ?? query.Text);
        var fetch = query.TopK * ParentFetchFactor;
        IReadOnlyList<ScoredPoint> points;
        if (query.Mode == SearchMode.Hybrid && sparse.Indices.Length > 0)
        {
            // Both rankings are filtered, then fused by rank (RRF), so neither score scale has to match the other.
            var candidates = (ulong)Math.Max(query.TopK * PrefetchFactor, MinPrefetch);
            var prefetch = new List<PrefetchQuery>
            {
                new() { Query = query.Dense, Using = DenseVector, Filter = filter, Limit = candidates },
                new() { Query = new VectorInput { Sparse = new Qdrant.Client.Grpc.SparseVector { Values = { sparse.Values }, Indices = { sparse.Indices } } }, Using = SparseVectorName, Filter = filter, Limit = candidates },
            };
            points = await _client.QueryAsync(options.Collection, prefetch: prefetch, query: Fusion.Rrf, limit: (ulong)fetch, cancellationToken: ct);
        }
        else
        {
            points = await _client.QueryAsync(options.Collection, query: query.Dense, usingVector: DenseVector, filter: filter, limit: (ulong)fetch, cancellationToken: ct);
        }
        return ParentExpansion.Collapse(points.Select(p => new SearchHit(ToChunk(p.Payload), p.Score)), query.TopK);
    }

    public async Task<ulong> CountAsync(CancellationToken ct) =>
        await Retry(() => _client.CountAsync(options.Collection, exact: true, cancellationToken: ct), ct);

    private static string DocTypeName(DocType type) => type.ToString().ToLowerInvariant();

    private static DocChunk ToChunk(IDictionary<string, Value> payload) => new(
        Text: payload[TextKey].StringValue,
        Source: payload[SourceKey].StringValue,
        Page: payload.TryGetValue(PageKey, out var page) && page.KindCase == Value.KindOneofCase.IntegerValue ? (int)page.IntegerValue : null,
        ChunkIndex: (int)payload[ChunkIndexKey].IntegerValue,
        DocType: Enum.Parse<DocType>(payload[DocTypeKey].StringValue, ignoreCase: true),
        ComponentId: payload.TryGetValue(ComponentIdKey, out var cid) && cid.KindCase == Value.KindOneofCase.StringValue ? cid.StringValue : null,
        Heading: null,
        Parent: payload.TryGetValue(ParentTextKey, out var parent) && parent.KindCase == Value.KindOneofCase.StringValue ? parent.StringValue : null);
}
