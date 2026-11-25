namespace FpvBuildAdvisor.Core.VectorStore;

/// <summary>A sparse vector: ascending term indices with their weights.</summary>
public sealed record SparseVector(uint[] Indices, float[] Values)
{
    // Records compare arrays by reference; compare by content so equal texts encode to equal vectors.
    public bool Equals(SparseVector? other) =>
        other is not null && Indices.AsSpan().SequenceEqual(other.Indices) && Values.AsSpan().SequenceEqual(other.Values);

    public override int GetHashCode() => HashCode.Combine(Indices.Length, Indices.FirstOrDefault(), Values.FirstOrDefault());
}

/// <summary>
/// Turns text into a term-frequency sparse vector on the client; Qdrant applies IDF to the stored vectors
/// (<c>Modifier.Idf</c>). Terms are lower-cased runs of letters and digits, so pad names such as TX5 and 4V5 stay
/// whole, which is what dense embeddings blur. This is TF-IDF, not full BM25: there is no document-length normalization.
/// </summary>
public static class SparseEncoder
{
    public static SparseVector Encode(string text)
    {
        var weights = new SortedDictionary<uint, float>();
        foreach (var term in Terms(text))
        {
            var index = Hash(term);
            weights[index] = weights.GetValueOrDefault(index) + 1f;
        }
        return new SparseVector([.. weights.Keys], [.. weights.Values]);
    }

    private static IEnumerable<string> Terms(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isTermChar = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (isTermChar && start < 0) start = i;
            else if (!isTermChar && start >= 0)
            {
                yield return text[start..i].ToLowerInvariant();
                start = -1;
            }
        }
    }

    /// <summary>FNV-1a, 32 bit: stable across runs and machines (string.GetHashCode is randomized per process).</summary>
    private static uint Hash(string term)
    {
        var hash = 2166136261u;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(term))
            hash = (hash ^ b) * 16777619u;
        return hash;
    }
}
