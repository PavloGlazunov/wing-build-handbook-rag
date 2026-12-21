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
    public async Task EmbedQueryAsync_RepeatedQuery_IsAnsweredFromDisk()
    {
        // Arrange
        var query = "GPS pads";

        // Act
        var first = await Cache().EmbedQueryAsync(query, CancellationToken.None);
        var second = await Cache().EmbedQueryAsync(query, CancellationToken.None);

        // Assert
        _inner.Inputs.Should().Equal("GPS pads");
        second.Should().Equal(first);
    }

    [Fact]
    public async Task GenerateAsync_SomeQueriesCached_SendsOnlyUnseenQueriesAndKeepsOrder()
    {
        // Arrange
        await Cache().EmbedQueryAsync("b", CancellationToken.None);
        _inner.Inputs.Clear();

        // Act
        var result = await Cache().GenerateAsync(["a", "b", "ccc"], new EmbeddingGenerationOptions
        {
            AdditionalProperties = new AdditionalPropertiesDictionary { [EmbeddingExtensions.PurposeKey] = EmbeddingPurpose.Query },
        });

        // Assert
        _inner.Inputs.Should().Equal("a", "ccc");
        result.Select(e => e.Vector.Length).Should().Equal(8, 8, 8);
        var expected = await new FakeEmbeddingGenerator().GenerateAsync(["a", "b", "ccc"]);
        result.Select(e => e.Vector.ToArray()).Should().BeEquivalentTo(expected.Select(e => e.Vector.ToArray()), o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task EmbedDocumentsAsync_RepeatedDocuments_AreNeverCached()
    {
        // Arrange
        var documents = new[] { "chunk" };

        // Act
        await Cache().EmbedDocumentsAsync(documents, CancellationToken.None);
        await Cache().EmbedDocumentsAsync(documents, CancellationToken.None);

        // Assert
        _inner.Inputs.Should().Equal("chunk", "chunk");
        Directory.Exists(_dir).Should().BeFalse();
    }

    [Fact]
    public async Task EmbedQueryAsync_SameTextWithDifferentModelIdentity_DoesNotReuseVector()
    {
        // Arrange
        var query = "GPS pads";

        // Act
        await Cache("vertex|model-a|768").EmbedQueryAsync(query, CancellationToken.None);
        await Cache("vertex|model-b|768").EmbedQueryAsync(query, CancellationToken.None);

        // Assert
        _inner.Inputs.Should().HaveCount(2);
    }

    [Fact]
    public async Task EmbedQueryAsync_DamagedCacheFile_IsIgnoredAndReplaced()
    {
        // Arrange
        await Cache().EmbedQueryAsync("GPS pads", CancellationToken.None);
        foreach (var file in Directory.GetFiles(_dir, "*.bin")) File.WriteAllBytes(file, [1, 2, 3]);

        // Act
        var vector = await Cache().EmbedQueryAsync("GPS pads", CancellationToken.None);
        var inputsAfterDamagedRead = _inner.Inputs.Count;
        var vectorAfterReplace = await Cache().EmbedQueryAsync("GPS pads", CancellationToken.None);

        // Assert
        vector.Should().HaveCount(8);
        inputsAfterDamagedRead.Should().Be(2);
        vectorAfterReplace.Should().Equal(vector);
        _inner.Inputs.Should().HaveCount(2);
    }
}
