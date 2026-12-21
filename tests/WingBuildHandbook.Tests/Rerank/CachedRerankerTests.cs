using FluentAssertions;
using WingBuildHandbook.Core.Rerank;

namespace WingBuildHandbook.Tests.Rerank;

public sealed class CachedRerankerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fpv-rerank-cache-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Scores each passage by its length and records which passages it was asked about.</summary>
    private sealed class CountingReranker : IReranker
    {
        public List<string> Asked { get; } = [];

        public Task<IReadOnlyList<float>> ScoreAsync(string query, IReadOnlyList<string> passages, CancellationToken ct)
        {
            Asked.AddRange(passages);
            return Task.FromResult<IReadOnlyList<float>>(passages.Select(p => (float)p.Length).ToList());
        }
    }

    private CachedReranker Create(IReranker inner, string identity = "tei|bge|512") => new(inner, _dir, _ => Task.FromResult(identity));

    [Fact]
    public async Task ScoreAsync_RepeatedQuestion_IsAnsweredFromDisk()
    {
        // Arrange
        var inner = new CountingReranker();

        // Act
        var first = await Create(inner).ScoreAsync("q", ["aa", "bbbb"], CancellationToken.None);
        var second = await Create(inner).ScoreAsync("q", ["aa", "bbbb"], CancellationToken.None);

        // Assert
        second.Should().Equal(first);
        inner.Asked.Should().Equal("aa", "bbbb");
    }

    [Fact]
    public async Task ScoreAsync_SomePassagesCached_SendsOnlyUnseenPassagesAndKeepsPositions()
    {
        // Arrange
        var inner = new CountingReranker();
        await Create(inner).ScoreAsync("q", ["aa", "bbbb"], CancellationToken.None);
        inner.Asked.Clear();

        // Act
        var scores = await Create(inner).ScoreAsync("q", ["cccccc", "aa", "dddddddd", "bbbb"], CancellationToken.None);

        // Assert
        inner.Asked.Should().Equal("cccccc", "dddddddd");
        scores.Should().Equal(6f, 2f, 8f, 4f);
    }

    [Fact]
    public async Task ScoreAsync_DifferentQueryForSamePassage_QueryIsPartOfKey()
    {
        // Arrange
        var inner = new CountingReranker();
        var cache = Create(inner);

        // Act
        await cache.ScoreAsync("one", ["aa"], CancellationToken.None);
        await cache.ScoreAsync("two", ["aa"], CancellationToken.None);

        // Assert
        inner.Asked.Should().HaveCount(2);
    }

    [Fact]
    public async Task ScoreAsync_ScoreFromOtherModelOrInputLength_IsNeverReused()
    {
        // Arrange
        var inner = new CountingReranker();

        // Act
        await Create(inner, "tei|bge|512").ScoreAsync("q", ["aa"], CancellationToken.None);
        await Create(inner, "tei|bge|8192").ScoreAsync("q", ["aa"], CancellationToken.None);

        // Assert
        inner.Asked.Should().HaveCount(2);
    }

    [Fact]
    public async Task ScoreAsync_TwoCalls_AsksIdentityOnce()
    {
        // Arrange
        var asked = 0;
        var cache = new CachedReranker(new CountingReranker(), _dir, _ => { asked++; return Task.FromResult("id"); });

        // Act
        await cache.ScoreAsync("q", ["a"], CancellationToken.None);
        await cache.ScoreAsync("q", ["b"], CancellationToken.None);

        // Assert
        asked.Should().Be(1);
    }

    [Fact]
    public async Task ScoreAsync_CorruptCacheFile_AsksInnerAgainInsteadOfFailing()
    {
        // Arrange
        var inner = new CountingReranker();
        await Create(inner).ScoreAsync("q", ["aa"], CancellationToken.None);
        foreach (var file in Directory.GetFiles(_dir)) File.WriteAllBytes(file, [1, 2]);
        inner.Asked.Clear();

        // Act
        var scores = await Create(inner).ScoreAsync("q", ["aa"], CancellationToken.None);

        // Assert
        scores.Should().Equal(2f);
        inner.Asked.Should().Equal("aa");
    }

    [Fact]
    public async Task ScoreAsync_EveryPairCachedAndEmptyInput_AsksNothing()
    {
        // Arrange
        var inner = new CountingReranker();
        var cache = Create(inner);
        await cache.ScoreAsync("q", ["aa"], CancellationToken.None);
        inner.Asked.Clear();

        // Act
        await cache.ScoreAsync("q", ["aa"], CancellationToken.None);
        var empty = await cache.ScoreAsync("q", [], CancellationToken.None);

        // Assert
        inner.Asked.Should().BeEmpty();
        empty.Should().BeEmpty();
    }
}
