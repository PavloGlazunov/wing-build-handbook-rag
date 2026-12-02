using FluentAssertions;
using Microsoft.Extensions.AI;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Embeddings;

public class QueryEmbeddingCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fpv-embcache-" + Guid.NewGuid().ToString("N"));
    private readonly FakeEmbeddingGenerator _inner = new();

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private QueryEmbeddingCache Cache(string identity = "vertex|m|8") => new(_inner, _dir, identity);

    [Fact]
    public async Task A_repeated_query_is_answered_from_disk()
    {
        var first = await Cache().EmbedQueryAsync("GPS pads", CancellationToken.None);
        var second = await Cache().EmbedQueryAsync("GPS pads", CancellationToken.None);

        _inner.Inputs.Should().Equal("GPS pads");
        second.Should().Equal(first);
    }

    [Fact]
    public async Task Only_the_queries_not_seen_before_go_to_the_service_and_the_order_is_kept()
    {
        await Cache().EmbedQueryAsync("b", CancellationToken.None);
        _inner.Inputs.Clear();

        var result = await Cache().GenerateAsync(["a", "b", "ccc"], new EmbeddingGenerationOptions
        {
            AdditionalProperties = new AdditionalPropertiesDictionary { [EmbeddingExtensions.PurposeKey] = EmbeddingPurpose.Query },
        });

        _inner.Inputs.Should().Equal("a", "ccc");
        result.Select(e => e.Vector.Length).Should().Equal(8, 8, 8);
        var expected = await new FakeEmbeddingGenerator().GenerateAsync(["a", "b", "ccc"]);
        result.Select(e => e.Vector.ToArray()).Should().BeEquivalentTo(expected.Select(e => e.Vector.ToArray()), o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task Documents_are_never_cached()
    {
        await Cache().EmbedDocumentsAsync(["chunk"], CancellationToken.None);
        await Cache().EmbedDocumentsAsync(["chunk"], CancellationToken.None);

        _inner.Inputs.Should().Equal("chunk", "chunk");
        Directory.Exists(_dir).Should().BeFalse();
    }

    [Fact]
    public async Task A_query_text_does_not_reuse_a_vector_of_another_model()
    {
        await Cache("vertex|model-a|768").EmbedQueryAsync("GPS pads", CancellationToken.None);
        await Cache("vertex|model-b|768").EmbedQueryAsync("GPS pads", CancellationToken.None);

        _inner.Inputs.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_damaged_cache_file_is_ignored_and_replaced()
    {
        await Cache().EmbedQueryAsync("GPS pads", CancellationToken.None);
        foreach (var file in Directory.GetFiles(_dir, "*.bin")) File.WriteAllBytes(file, [1, 2, 3]);

        var vector = await Cache().EmbedQueryAsync("GPS pads", CancellationToken.None);

        vector.Should().HaveCount(8);
        _inner.Inputs.Should().HaveCount(2);
        (await Cache().EmbedQueryAsync("GPS pads", CancellationToken.None)).Should().Equal(vector);
        _inner.Inputs.Should().HaveCount(2);
    }
}
