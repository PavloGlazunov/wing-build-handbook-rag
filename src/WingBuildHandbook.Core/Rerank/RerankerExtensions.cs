using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Core.Rerank;

public static class RerankerExtensions
{
    /// <summary>
    /// Reorders first-stage <paramref name="hits"/> by cross-encoder score, best first; the returned hits carry the reranker's score.
    /// Equal scores keep their first-stage order. The caller decides how many candidates to fetch and how many to keep.
    /// </summary>
    public static async Task<IReadOnlyList<SearchHit>> RerankAsync(
        this IReranker reranker, string query, IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        if (hits.Count == 0) return hits;

        using var span = Telemetry.StartRerank(hits.Count);
        IReadOnlyList<float> scores;
        try
        {
            scores = await reranker.ScoreAsync(query, hits.Select(h => h.Chunk.Text).ToList(), ct);
            if (scores.Count != hits.Count)
                throw new InvalidOperationException($"Reranker returned {scores.Count} scores for {hits.Count} passages.");
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            span.Fail(e);
            throw;
        }

        return hits
            .Select((hit, i) => (Hit: hit with { Score = scores[i] }, Order: i))
            .OrderByDescending(x => x.Hit.Score)
            .ThenBy(x => x.Order)
            .Select(x => x.Hit)
            .ToList();
    }
}
