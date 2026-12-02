namespace WingBuildHandbook.Core.Eval;

/// <summary>A page of a source file. Relevance is judged per page so a labelled set survives re-chunking.</summary>
public sealed record PageRef(string Source, int? Page);

public static class RetrievalMetrics
{
    /// <summary>Share of the relevant pages that appear among the first <paramref name="k"/> ranked chunks.</summary>
    public static double RecallAtK(IReadOnlyList<PageRef> ranked, IReadOnlyList<PageRef> relevant, int k)
    {
        RequireRelevant(relevant);
        var found = ranked.Take(k).Where(r => IsRelevant(r, relevant)).Select(Key).Distinct().Count();
        return (double)found / relevant.Select(Key).Distinct().Count();
    }

    /// <summary>1 / rank of the first relevant chunk; 0 when none was retrieved.</summary>
    public static double ReciprocalRank(IReadOnlyList<PageRef> ranked, IReadOnlyList<PageRef> relevant)
    {
        RequireRelevant(relevant);
        for (var i = 0; i < ranked.Count; i++)
            if (IsRelevant(ranked[i], relevant)) return 1.0 / (i + 1);
        return 0;
    }

    private static bool IsRelevant(PageRef hit, IReadOnlyList<PageRef> relevant) => relevant.Any(r => Key(r) == Key(hit));

    private static (string, int?) Key(PageRef r) => (r.Source.ToUpperInvariant(), r.Page);

    private static void RequireRelevant(IReadOnlyList<PageRef> relevant)
    {
        if (relevant.Count == 0) throw new ArgumentException("a retrieval case needs at least one relevant page", nameof(relevant));
    }
}
