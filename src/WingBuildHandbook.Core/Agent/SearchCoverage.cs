using System.Text;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Core.Agent;

/// <summary>
/// What a <c>search_docs</c> call left out, in terms the model can act on. <see cref="Complete"/> is always false: a search without a gap has no report.
/// </summary>
/// <param name="MissingComponentIds">Catalog parts the question names but that none of the results belong to.</param>
/// <param name="MissingTerms">Part numbers or settings in the search text that none of the results contain.</param>
/// <param name="Hint">The next step for the model, in words.</param>
public sealed record CoverageReport(bool Complete, IReadOnlyList<string> MissingComponentIds, IReadOnlyList<string> MissingTerms, string Hint);

/// <summary>
/// Deterministic check of a search result against the question: does every catalog part the question names have a result, and does an
/// identifier in the search text appear in any result. The code finds the gap, the model decides whether to search again. There is no
/// score threshold: Vertex and bge-m3 scores sit on different scales, so a cut-off would be a guess.
/// </summary>
public static class SearchCoverage
{
    public static CoverageReport? Assess(
        string query, string searched, string? componentId, DocType? docType, IReadOnlyList<SearchHit> hits, ComponentRouter router)
    {
        if (hits.Count == 0) return null;

        // An explicit componentId or the guide filter says which documents the model wants; only an open search can miss a named part.
        List<string> missingParts = [];
        if (componentId is null && docType != DocType.Guide)
        {
            var present = hits.Select(h => h.Chunk.ComponentId).Where(id => id is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
            missingParts = router.NamedIds(query, searched).Where(id => !present.Contains(id)).ToList();
        }

        var text = hits.Select(h => Squeeze(h.Chunk.Text)).ToList();
        var missingTerms = PartNumberDetector.Identifiers(searched, router.IsName)
            .Where(term => !text.Any(t => t.Contains(Squeeze(term), StringComparison.Ordinal)))
            .ToList();

        if (missingParts.Count == 0 && missingTerms.Count == 0) return null;

        List<string> hint = [];
        if (missingParts.Count > 0)
            hint.Add($"The question names {string.Join(", ", missingParts)}, but no result comes from its documents. Search again once per such part with componentId set to its id.");
        if (missingTerms.Count > 0)
            hint.Add($"No result contains {string.Join(", ", missingTerms)}. Search again with other englishQuery wording, or say the documents do not state it.");
        return new CoverageReport(false, missingParts, missingTerms, string.Join(' ', hint));
    }

    /// <summary>Letters and digits only, lowercase: "SAM-M10Q-00B" and "sam m10q 00b" are the same text.</summary>
    private static string Squeeze(string text)
    {
        var squeezed = new StringBuilder(text.Length);
        foreach (var c in text)
            if (char.IsAsciiLetterOrDigit(c)) squeezed.Append(char.ToLowerInvariant(c));
        return squeezed.ToString();
    }
}
