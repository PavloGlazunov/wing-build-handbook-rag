using FluentAssertions;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.Rerank;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.Rerank;

public class RerankerExtensionsTests
{
    private sealed class FakeReranker(Func<string, IReadOnlyList<string>, IReadOnlyList<float>> score) : IReranker
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<float>> ScoreAsync(string query, IReadOnlyList<string> passages, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(score(query, passages));
        }
    }

    private static SearchHit Hit(string text, float score = 0.1f) => new(new DocChunk(text, "doc.pdf", 1, 0, DocType.Datasheet, null), score);

    [Fact]
    public async Task RerankAsync_ScoredHits_ReturnsBestRerankerScoreFirstCarryingThatScore()
    {
        // Arrange
        var reranker = new FakeReranker((_, p) => p.Select(t => (float)t.Length).ToList());

        // Act
        var result = await reranker.RerankAsync("q", [Hit("aa"), Hit("a"), Hit("aaaa")], CancellationToken.None);

        // Assert
        result.Select(h => h.Chunk.Text).Should().Equal("aaaa", "aa", "a");
        result.Select(h => h.Score).Should().Equal(4f, 2f, 1f);
    }

    [Fact]
    public async Task RerankAsync_EqualScores_KeepsFirstStageOrder()
    {
        // Arrange
        var reranker = new FakeReranker((_, p) => p.Select(_ => 1f).ToList());

        // Act
        var result = await reranker.RerankAsync("q", [Hit("x"), Hit("y"), Hit("z")], CancellationToken.None);

        // Assert
        result.Select(h => h.Chunk.Text).Should().Equal("x", "y", "z");
    }

    [Fact]
    public async Task RerankAsync_QueryAndHits_PassesQueryAndChunkTextsToReranker()
    {
        // Arrange
        string? seenQuery = null;
        IReadOnlyList<string>? seenPassages = null;
        var reranker = new FakeReranker((q, p) => { seenQuery = q; seenPassages = p; return p.Select(_ => 0f).ToList(); });

        // Act
        await reranker.RerankAsync("which pad", [Hit("first"), Hit("second")], CancellationToken.None);

        // Assert
        seenQuery.Should().Be("which pad");
        seenPassages.Should().Equal("first", "second");
    }

    [Fact]
    public async Task RerankAsync_NoHits_DoesNotCallReranker()
    {
        // Arrange
        var reranker = new FakeReranker((_, _) => throw new InvalidOperationException("must not be called"));

        // Act
        var result = await reranker.RerankAsync("q", [], CancellationToken.None);

        // Assert
        result.Should().BeEmpty();
        reranker.Calls.Should().Be(0);
    }

    [Fact]
    public async Task RerankAsync_WrongNumberOfScores_ThrowsInvalidOperationExceptionInsteadOfMisaligning()
    {
        // Arrange
        var reranker = new FakeReranker((_, _) => [1f]);

        // Act
        var act = () => reranker.RerankAsync("q", [Hit("a"), Hit("b")], CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*1 scores for 2 passages*");
    }
}
