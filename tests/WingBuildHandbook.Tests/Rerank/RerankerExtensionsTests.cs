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
    public async Task Hits_come_back_best_reranker_score_first_carrying_that_score()
    {
        var reranker = new FakeReranker((_, p) => p.Select(t => (float)t.Length).ToList());

        var result = await reranker.RerankAsync("q", [Hit("aa"), Hit("a"), Hit("aaaa")], CancellationToken.None);

        result.Select(h => h.Chunk.Text).Should().Equal("aaaa", "aa", "a");
        result.Select(h => h.Score).Should().Equal(4f, 2f, 1f);
    }

    [Fact]
    public async Task Equal_scores_keep_the_first_stage_order()
    {
        var reranker = new FakeReranker((_, p) => p.Select(_ => 1f).ToList());

        var result = await reranker.RerankAsync("q", [Hit("x"), Hit("y"), Hit("z")], CancellationToken.None);

        result.Select(h => h.Chunk.Text).Should().Equal("x", "y", "z");
    }

    [Fact]
    public async Task The_query_and_the_chunk_texts_are_what_the_reranker_sees()
    {
        string? seenQuery = null;
        IReadOnlyList<string>? seenPassages = null;
        var reranker = new FakeReranker((q, p) => { seenQuery = q; seenPassages = p; return p.Select(_ => 0f).ToList(); });

        await reranker.RerankAsync("which pad", [Hit("first"), Hit("second")], CancellationToken.None);

        seenQuery.Should().Be("which pad");
        seenPassages.Should().Equal("first", "second");
    }

    [Fact]
    public async Task No_hits_are_not_sent_to_the_reranker()
    {
        var reranker = new FakeReranker((_, _) => throw new InvalidOperationException("must not be called"));

        var result = await reranker.RerankAsync("q", [], CancellationToken.None);

        result.Should().BeEmpty();
        reranker.Calls.Should().Be(0);
    }

    [Fact]
    public async Task A_wrong_number_of_scores_is_an_error_not_a_silent_misalignment()
    {
        var reranker = new FakeReranker((_, _) => [1f]);

        var act = () => reranker.RerankAsync("q", [Hit("a"), Hit("b")], CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*1 scores for 2 passages*");
    }
}
