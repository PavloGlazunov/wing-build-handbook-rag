using FluentAssertions;
using FpvBuildAdvisor.Core.Ingest;
using FpvBuildAdvisor.Core.VectorStore;

namespace FpvBuildAdvisor.Tests.VectorStore;

/// <summary>Runs only with FPV_QDRANT_TEST=1 and a local Qdrant (podman/qdrant.ps1).</summary>
public class QdrantDocStoreIntegrationTests
{
    private static bool Enabled => Environment.GetEnvironmentVariable("FPV_QDRANT_TEST") == "1";

    private static QdrantOptions Options(string collection, int size = 8) =>
        new() { Host = "localhost", Port = 6334, Collection = collection, VectorSize = size };

    private static float[] Vec(int size, float seed) => Enumerable.Range(0, size).Select(i => seed + i * 0.01f).ToArray();

    private static DocChunk Chunk(int i, DocType type, string? component) =>
        new($"text {i}", "sheet.pdf", Page: i + 1, ChunkIndex: i, type, component);

    [SkippableFact]
    public async Task Upsert_twice_does_not_duplicate()
    {
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_dup_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        var chunks = Enumerable.Range(0, 3).Select(i => Chunk(i, DocType.Datasheet, "fc")).ToList();
        var vectors = chunks.Select(c => Vec(8, c.ChunkIndex)).ToList();

        await store.UpsertAsync(chunks, vectors, CancellationToken.None);
        await store.UpsertAsync(chunks, vectors, CancellationToken.None);

        (await store.CountAsync(CancellationToken.None)).Should().Be(3);
    }

    [SkippableFact]
    public async Task DeleteDocument_removes_only_that_source_and_component()
    {
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_del_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        var chunks = new List<DocChunk>
        {
            Chunk(0, DocType.Datasheet, "fc"), Chunk(1, DocType.Datasheet, "fc"),
            Chunk(0, DocType.Datasheet, "gps"), Chunk(0, DocType.Guide, null),
        };
        await store.UpsertAsync(chunks, chunks.Select(_ => Vec(8, 1f)).ToList(), CancellationToken.None);

        await store.DeleteDocumentAsync("sheet.pdf", "fc", CancellationToken.None);
        (await store.CountAsync(CancellationToken.None)).Should().Be(2);

        await store.DeleteDocumentAsync("sheet.pdf", null, CancellationToken.None);
        (await store.CountAsync(CancellationToken.None)).Should().Be(1);
    }

    [SkippableFact]
    public async Task Search_filters_by_docType_and_componentId()
    {
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var store = new QdrantDocStore(Options($"t_filter_{Guid.NewGuid():N}"));
        await store.EnsureCollectionAsync(CancellationToken.None);
        var chunks = new List<DocChunk>
        {
            Chunk(0, DocType.Datasheet, "fc-a"), Chunk(1, DocType.Datasheet, "fc-b"), Chunk(2, DocType.Guide, null),
        };
        await store.UpsertAsync(chunks, chunks.Select(_ => Vec(8, 1f)).ToList(), CancellationToken.None);

        var guides = await store.SearchAsync(Vec(8, 1f), DocType.Guide, null, 10, CancellationToken.None);
        var fcA = await store.SearchAsync(Vec(8, 1f), null, "fc-a", 10, CancellationToken.None);

        guides.Should().ContainSingle().Which.Chunk.DocType.Should().Be(DocType.Guide);
        fcA.Should().ContainSingle().Which.Chunk.ComponentId.Should().Be("fc-a");
    }

    [SkippableFact]
    public async Task EnsureCollection_throws_on_vector_size_mismatch()
    {
        Skip.IfNot(Enabled, "set FPV_QDRANT_TEST=1 and start podman/qdrant.ps1");
        var name = $"t_size_{Guid.NewGuid():N}";
        await new QdrantDocStore(Options(name, 8)).EnsureCollectionAsync(CancellationToken.None);

        var act = () => new QdrantDocStore(Options(name, 768)).EnsureCollectionAsync(CancellationToken.None);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*8*").WithMessage("*768*");
    }
}
