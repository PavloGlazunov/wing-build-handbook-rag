using System.Globalization;
using System.Text;

namespace WingBuildHandbook.Core.Eval;

/// <summary>What a retrieval eval run measured: kept next to its numbers so a baseline can be reproduced.</summary>
public sealed record RetrievalRunInfo(DateOnly Date, string Commit, string Embeddings, ulong Chunks, string Mode, int K, bool NoDiagrams);

/// <summary>
/// The markdown block EVALS.md keeps per baseline: a heading with date, commit, embeddings, mode and collection size (all chunks, also with diagrams excluded from the ranking), one row
/// per language, filter scope and tag, and the cases that missed a relevant page. Generated, so numbers are not copied by hand.
/// </summary>
public static class RetrievalReport
{
    public static string Markdown(RetrievalSummary summary, RetrievalRunInfo run)
    {
        var cases = summary.Results.Select(r => r.Case).ToList();
        var rows = new List<(string Slice, RetrievalAggregate Aggregate)> { ("all", summary.For(null)) };
        rows.AddRange(cases.Select(c => c.Lang).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)
            .Select(lang => (lang, summary.For(lang))));
        rows.AddRange(new[] { "component", "doctype", "none" }
            .Select(scope => ($"filter: {scope}", summary.Aggregate(c => c.Scope == scope))));
        rows.AddRange(cases.SelectMany(c => c.Tags ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(tag => ($"tag: {tag}", summary.Aggregate(c => c.Tags?.Contains(tag) == true))));

        var md = new StringBuilder();
        md.Append(CultureInfo.InvariantCulture, $"### {run.Date:yyyy-MM-dd} · {run.Commit} · {run.Embeddings} · {run.Mode} · top {run.K}");
        if (run.NoDiagrams) md.Append(" · diagrams excluded");
        md.Append(CultureInfo.InvariantCulture, $" · {run.Chunks} chunks in collection").AppendLine().AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"| Slice | Cases | recall@{run.K} | MRR |");
        md.AppendLine("|---|---|---|---|");
        foreach (var (slice, a) in rows.Where(r => r.Aggregate.Count > 0))
            md.AppendLine(CultureInfo.InvariantCulture, $"| {slice} | {a.Count} | {a.MeanRecall:0.00} | {a.Mrr:0.00} |");

        var misses = summary.Results.Where(r => r.Recall < 1).OrderBy(r => r.Recall).ThenBy(r => r.Case.Id, StringComparer.Ordinal).ToList();
        md.AppendLine();
        md.AppendLine(misses.Count == 0
            ? $"All cases fully found at top {run.K}."
            : string.Create(CultureInfo.InvariantCulture,
                $"Not fully found (recall@{run.K} < 1): {string.Join(", ", misses.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Case.Id} {r.Recall:0.00}")))}"));
        return md.ToString();
    }
}
