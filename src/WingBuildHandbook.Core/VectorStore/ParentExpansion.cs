namespace WingBuildHandbook.Core.VectorStore;

/// <summary>Small-to-big at search time: hits on small chunks give way to the larger section they belong to.</summary>
public static class ParentExpansion
{
    /// <summary>
    /// Replaces each hit that has a <see cref="DocChunk.Parent"/> with that parent text and keeps only the best-scoring hit per
    /// parent, then the first <paramref name="topK"/>. Hits without a parent pass through, so an ordinary index is unchanged.
    /// <paramref name="hits"/> must be ordered best first.
    /// </summary>
    public static IReadOnlyList<SearchHit> Collapse(IEnumerable<SearchHit> hits, int topK)
    {
        var seen = new HashSet<(string Source, string? Component, string Text)>();
        var result = new List<SearchHit>();
        foreach (var hit in hits)
        {
            var chunk = hit.Chunk.Parent is { } parent ? hit.Chunk with { Text = parent, Parent = null } : hit.Chunk;
            if (!seen.Add((chunk.Source, chunk.ComponentId, chunk.Text))) continue;
            result.Add(hit with { Chunk = chunk });
            if (result.Count == topK) break;
        }
        return result;
    }
}
