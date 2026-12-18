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
    public async Task A_repeated_question_is_answered_from_disk()
    {
        var inner = new CountingReranker();

        var first = await Create(inner).ScoreAsync("q", ["aa", "bbbb"], CancellationToken.None);
        var second = await Create(inner).ScoreAsync("q", ["aa", "bbbb"], CancellationToken.None);

        second.Should().Equal(first);
        inner.Asked.Should().Equal("aa", "bbbb");
    }

    [Fact]
    public async Task Only_the_passages_not_seen_before_are_sent_and_scores_keep_their_positions()
    {
        var inner = new CountingReranker();
        await Create(inner).ScoreAsync("q", ["aa", "bbbb"], CancellationToken.None);
        inner.Asked.Clear();

        var scores = await Create(inner).ScoreAsync("q", ["cccccc", "aa", "dddddddd", "bbbb"], CancellationToken.None);

        inner.Asked.Should().Equal("cccccc", "dddddddd");
        scores.Should().Equal(6f, 2f, 8f, 4f);
    }

    [Fact]
    public async Task The_query_is_part_of_the_key()
    {
        var inner = new CountingReranker();
        var cache = Create(inner);

        await cache.ScoreAsync("one", ["aa"], CancellationToken.None);
        await cache.ScoreAsync("two", ["aa"], CancellationToken.None);

        inner.Asked.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_score_from_another_model_or_input_length_is_never_reused()
    {
        var inner = new CountingReranker();

        await Create(inner, "tei|bge|512").ScoreAsync("q", ["aa"], CancellationToken.None);
        await Create(inner, "tei|bge|8192").ScoreAsync("q", ["aa"], CancellationToken.None);

        inner.Asked.Should().HaveCount(2);
    }

    [Fact]
    public async Task The_identity_is_asked_once()
    {
        var asked = 0;
        var cache = new CachedReranker(new CountingReranker(), _dir, _ => { asked++; return Task.FromResult("id"); });

        await cache.ScoreAsync("q", ["a"], CancellationToken.None);
        await cache.ScoreAsync("q", ["b"], CancellationToken.None);

        asked.Should().Be(1);
    }

    [Fact]
    public async Task A_corrupt_cache_file_is_asked_again_instead_of_failing()
    {
        var inner = new CountingReranker();
        await Create(inner).ScoreAsync("q", ["aa"], CancellationToken.None);
        foreach (var file in Directory.GetFiles(_dir)) File.WriteAllBytes(file, [1, 2]);
        inner.Asked.Clear();

        var scores = await Create(inner).ScoreAsync("q", ["aa"], CancellationToken.None);

        scores.Should().Equal(2f);
        inner.Asked.Should().Equal("aa");
    }

    [Fact]
    public async Task Nothing_is_asked_when_every_pair_is_cached_and_empty_input_is_fine()
    {
        var inner = new CountingReranker();
        var cache = Create(inner);
        await cache.ScoreAsync("q", ["aa"], CancellationToken.None);
        inner.Asked.Clear();

        await cache.ScoreAsync("q", ["aa"], CancellationToken.None);
        var empty = await cache.ScoreAsync("q", [], CancellationToken.None);

        inner.Asked.Should().BeEmpty();
        empty.Should().BeEmpty();
    }
}
