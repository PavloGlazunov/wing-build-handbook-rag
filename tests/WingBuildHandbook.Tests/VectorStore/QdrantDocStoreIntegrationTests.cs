using FluentAssertions;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Infrastructure.VectorStore;

namespace WingBuildHandbook.Tests.VectorStore;

/// <summary>Runs only with FPV_QDRANT_TEST=1 and a local Qdrant (podman/qdrant.ps1).</summary>
public class QdrantDocStoreIntegrationTests : IAsyncLifetime
{
    private static bool Enabled => Environment.GetEnvironmentVariable("FPV_QDRANT_TEST") == "1";

    /// <summary>Collections the test created; deleted afterwards so runs do not pile up t_* collections in Qdrant.</summary>
    private readonly List<string> _created = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_created.Count == 0) return;
        var client = new Qdrant.Client.QdrantClient("localhost", 6334);
        foreach (var name in _created.Distinct().Where(n => n.StartsWith("t_", StringComparison.Ordinal)))
        {
            try { await client.DeleteCollectionAsync(name); }
            catch (Exception e) when (e is Grpc.Core.RpcException or Qdrant.Client.QdrantException)
            {
                // Already gone, or Qdrant stopped: nothing left to clean.
            }
        }
    }

    private QdrantOptions Options(string collection, int size = 8)
    {
        _created.Add(collection);
        return new() { Host = "localhost", Port = 6334, Collection = collection, VectorSize = size };
    }

    private static float[] Vec(int size, float seed) => Enumerable.Range(0, size).Select(i => seed + i * 0.01f).ToArray();

    private static DocChunk Chunk(int i, DocType type, string? component) =>
        new($"text {i}", "sheet.pdf", Page: i + 1, ChunkIndex: i, type, component);

    [SkippableFact]
    public async Task UpsertAsync_SameChunksTwice_DoesNotDuplicate()
    {
        // Arrange
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_dup_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        var chunks = Enumerable.Range(0, 3).Select(i => Chunk(i, DocType.Datasheet, "fc")).ToList();
        var vectors = chunks.Select(c => Vec(8, c.ChunkIndex)).ToList();

        // Act
        await store.UpsertAsync(chunks, vectors, CancellationToken.None);
        await store.UpsertAsync(chunks, vectors, CancellationToken.None);

        // Assert
        (await store.CountAsync(CancellationToken.None)).Should().Be(3);
    }

    [SkippableFact]
    public async Task DeleteDocumentAsync_SourceAndComponent_RemovesOnlyThatSourceAndComponent()
    {
        // Arrange
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_del_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        var chunks = new List<DocChunk>
        {
            Chunk(0, DocType.Datasheet, "fc"), Chunk(1, DocType.Datasheet, "fc"),
            Chunk(0, DocType.Datasheet, "gps"), Chunk(0, DocType.Guide, null),
        };
        await store.UpsertAsync(chunks, chunks.Select(_ => Vec(8, 1f)).ToList(), CancellationToken.None);

        // Act
        await store.DeleteDocumentAsync("sheet.pdf", "fc", CancellationToken.None);
        var countAfterComponentDelete = await store.CountAsync(CancellationToken.None);
        await store.DeleteDocumentAsync("sheet.pdf", null, CancellationToken.None);
        var countAfterSourceDelete = await store.CountAsync(CancellationToken.None);

        // Assert
        countAfterComponentDelete.Should().Be(2);
        countAfterSourceDelete.Should().Be(1);
    }

    [SkippableFact]
    public async Task GetDocumentHashAsync_HashStoredPerDocument_IsRemovedWithDocument()
    {
        // Arrange
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_hash_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        var fc = new List<DocChunk> { Chunk(0, DocType.Datasheet, "fc"), Chunk(1, DocType.Datasheet, "fc") };
        var guide = new List<DocChunk> { Chunk(0, DocType.Guide, null) };
        await store.UpsertAsync(fc, fc.Select(_ => Vec(8, 1f)).ToList(), CancellationToken.None, "hash-fc");
        await store.UpsertAsync(guide, guide.Select(_ => Vec(8, 1f)).ToList(), CancellationToken.None);

        // Act
        var storedHash = await store.GetDocumentHashAsync("sheet.pdf", "fc", CancellationToken.None);
        var hashWithoutComponent = await store.GetDocumentHashAsync("sheet.pdf", null, CancellationToken.None);
        var hashOtherSource = await store.GetDocumentHashAsync("other.pdf", "fc", CancellationToken.None);
        await store.DeleteDocumentAsync("sheet.pdf", "fc", CancellationToken.None);
        var hashAfterDelete = await store.GetDocumentHashAsync("sheet.pdf", "fc", CancellationToken.None);

        // Assert
        storedHash.Should().Be("hash-fc");
        hashWithoutComponent.Should().BeNull();
        hashOtherSource.Should().BeNull();
        hashAfterDelete.Should().BeNull();
    }

    [SkippableFact]
    public async Task SearchAsync_DocTypeAndComponentIdFilters_ReturnsOnlyMatchingChunks()
    {
        // Arrange
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_filter_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        var chunks = new List<DocChunk>
        {
            Chunk(0, DocType.Datasheet, "fc-a"), Chunk(1, DocType.Datasheet, "fc-b"), Chunk(2, DocType.Guide, null),
        };
        await store.UpsertAsync(chunks, chunks.Select(_ => Vec(8, 1f)).ToList(), CancellationToken.None);

        // Act
        var guides = await store.SearchAsync(new SearchQuery(Vec(8, 1f), "x", DocType.Guide, null, 10), CancellationToken.None);
        var fcA = await store.SearchAsync(new SearchQuery(Vec(8, 1f), "x", null, "fc-a", 10), CancellationToken.None);

        // Assert
        guides.Should().ContainSingle().Which.Chunk.DocType.Should().Be(DocType.Guide);
        fcA.Should().ContainSingle().Which.Chunk.ComponentId.Should().Be("fc-a");
    }

    [SkippableFact]
    public async Task SearchAsync_HybridModeWithTiedDenseVectors_PutsExactTermMatchFirst()
    {
        // Arrange
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_hybrid_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        var chunks = new List<DocChunk>
        {
            new("servo outputs S1 S2 PWM", "sheet.pdf", 1, 0, DocType.Datasheet, "fc"),
            new("GPS pads TX5 RX5 4V5", "sheet.pdf", 2, 1, DocType.Datasheet, "fc"),
            new("battery sense Vbat Curr", "sheet.pdf", 3, 2, DocType.Datasheet, "fc"),
        };
        // Identical dense vectors: only the sparse (term) side can tell the chunks apart.
        await store.UpsertAsync(chunks, chunks.Select(_ => Vec(8, 1f)).ToList(), CancellationToken.None);

        // Act
        var hits = await store.SearchAsync(new SearchQuery(Vec(8, 1f), "TX5", null, null, 3, SearchMode.Hybrid), CancellationToken.None);

        // Assert
        hits.First().Chunk.Page.Should().Be(2);
    }

    [SkippableFact]
    public async Task SearchAsync_HybridModeWithSparseText_TakesTermsFromSparseText()
    {
        // Arrange
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_sparsetext_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        List<DocChunk> chunks =
        [
            new("servo outputs S1 S2 PWM", "sheet.pdf", 1, 0, DocType.Datasheet, "fc"),
            new("GPS pads TX5 RX5 4V5", "sheet.pdf", 2, 1, DocType.Datasheet, "fc"),
            new("battery sense Vbat Curr", "sheet.pdf", 3, 2, DocType.Datasheet, "fc"),
        ];
        await store.UpsertAsync(chunks, chunks.Select(_ => Vec(8, 1f)).ToList(), CancellationToken.None);

        // The text has no term the chunks contain; the sparse text names one.
        var query = new SearchQuery(Vec(8, 1f), "куди паяти", null, null, 3, SearchMode.Hybrid) { SparseText = "куди паяти GPS" };

        // Act
        var hits = await store.SearchAsync(query, CancellationToken.None);

        // Assert
        hits.First().Chunk.Page.Should().Be(2);
    }

    [SkippableFact]
    public async Task SearchAsync_HybridModeWithComponentFilter_StillAppliesFilter()
    {
        // Arrange
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_hybfilter_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        var chunks = new List<DocChunk>
        {
            new("GPS pads TX5 RX5", "a.pdf", 1, 0, DocType.Datasheet, "fc-a"),
            new("GPS pads TX5 RX5", "b.pdf", 1, 0, DocType.Datasheet, "fc-b"),
        };
        await store.UpsertAsync(chunks, chunks.Select(_ => Vec(8, 1f)).ToList(), CancellationToken.None);

        // Act
        var hits = await store.SearchAsync(new SearchQuery(Vec(8, 1f), "TX5", null, "fc-b", 5, SearchMode.Hybrid), CancellationToken.None);

        // Assert
        hits.Should().ContainSingle().Which.Chunk.ComponentId.Should().Be("fc-b");
    }

    [SkippableFact]
    public async Task EnsureCollectionAsync_OldUnnamedVectorLayout_ThrowsInvalidOperationException()
    {
        // Arrange
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var name = $"t_old_{Guid.NewGuid():N}";
        _created.Add(name);
        using var http = new HttpClient();
        (await http.PutAsync($"http://localhost:6333/collections/{name}",
            new StringContent("""{"vectors":{"size":8,"distance":"Cosine"}}""", System.Text.Encoding.UTF8, "application/json"))).EnsureSuccessStatusCode();

        // Act
        var act = () => new QdrantDocStore(Options(name)).EnsureCollectionAsync(CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*re-ingest*");
    }

    [SkippableFact]
    public async Task EnsureCollectionAsync_VectorSizeMismatch_ThrowsInvalidOperationException()
    {
        // Arrange
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var name = $"t_size_{Guid.NewGuid():N}";
        await new QdrantDocStore(Options(name, 8)).EnsureCollectionAsync(CancellationToken.None);

        // Act
        var act = () => new QdrantDocStore(Options(name, 768)).EnsureCollectionAsync(CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*8*").WithMessage("*768*");
    }
}
