namespace WingBuildHandbook.Core.Eval;

public sealed record RetrievalResult(RetrievalCase Case, IReadOnlyList<PageRef> Ranked, double Recall, double ReciprocalRank);

public sealed record RetrievalAggregate(int Count, double MeanRecall, double Mrr);

public sealed record RetrievalSummary(IReadOnlyList<RetrievalResult> Results)
{
    /// <summary>Means over the cases of one language, or over all cases when <paramref name="lang"/> is null.</summary>
    public RetrievalAggregate For(string? lang) =>
        Aggregate(c => lang is null || string.Equals(c.Lang, lang, StringComparison.OrdinalIgnoreCase));

    /// <summary>Means over the cases <paramref name="include"/> selects: a slice by filter scope, tag or anything else.</summary>
    public RetrievalAggregate Aggregate(Func<RetrievalCase, bool> include)
    {
        var rows = Results.Where(r => include(r.Case)).ToList();
        return rows.Count == 0
            ? new RetrievalAggregate(0, 0, 0)
            : new RetrievalAggregate(rows.Count, rows.Average(r => r.Recall), rows.Average(r => r.ReciprocalRank));
    }
}

public static class RetrievalEvaluator
{
    /// <summary>Runs every case through <paramref name="search"/> (ranked pages, best first) and scores recall@k and reciprocal rank.</summary>
    public static async Task<RetrievalSummary> RunAsync(
        IReadOnlyList<RetrievalCase> cases,
        Func<RetrievalCase, CancellationToken, Task<IReadOnlyList<PageRef>>> search,
        int k,
        CancellationToken ct)
    {
        var results = new List<RetrievalResult>();
        foreach (var retrievalCase in cases)
        {
            var ranked = await search(retrievalCase, ct);
            results.Add(new RetrievalResult(
                retrievalCase, ranked,
                RetrievalMetrics.RecallAtK(ranked, retrievalCase.Relevant, k),
                RetrievalMetrics.ReciprocalRank(ranked, retrievalCase.Relevant)));
        }
        return new RetrievalSummary(results);
    }
}
