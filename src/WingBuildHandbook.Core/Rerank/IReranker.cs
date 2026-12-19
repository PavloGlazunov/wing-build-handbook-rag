namespace WingBuildHandbook.Core.Rerank;

/// <summary>
/// Scores passages against a query with a cross-encoder: slower and sharper than embedding similarity, so it is run on the few
/// dozen candidates a first-stage search returns, not on the corpus. Implementations live in their own adapter project.
/// </summary>
public interface IReranker
{
    /// <summary>One relevance score per passage, in the order of <paramref name="passages"/>. Higher is more relevant; scores are only comparable within one call.</summary>
    Task<IReadOnlyList<float>> ScoreAsync(string query, IReadOnlyList<string> passages, CancellationToken ct);
}
