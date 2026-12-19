namespace WingBuildHandbook.Core.VectorStore;

/// <summary>A sparse vector: ascending term indices with their weights.</summary>
public sealed record SparseTerms(uint[] Indices, float[] Values);

/// <summary>
/// Turns text into a term-frequency sparse vector on the client; Qdrant applies IDF to the stored vectors
/// (<c>Modifier.Idf</c>). Terms are lower-cased runs of letters and digits, so pad names such as TX5 and 4V5 stay
/// whole, which is what dense embeddings blur; hyphen- or underscore-joined identifiers also count as one term. This is TF-IDF, not full BM25: there is no document-length normalization.
/// </summary>
public static class SparseEncoder
{
    public static SparseTerms Encode(string text)
    {
        var weights = new SortedDictionary<uint, float>();
        foreach (var term in Terms(text))
        {
            var index = Hash(term);
            weights[index] = weights.GetValueOrDefault(index) + 1f;
        }
        return new SparseTerms([.. weights.Keys], [.. weights.Values]);
    }

    /// <summary>
    /// Every run of letters and digits is a term. A chain of runs joined by a single '-' or '_' (or a '.' between digits) also
    /// yields the whole chain as one term, so SAM-M10Q-00B, fw_iterm_throw_limit and 2.4 match as written as well as by their parts.
    /// </summary>
    private static IEnumerable<string> Terms(string text)
    {
        var runs = new List<(int Start, int End)>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isTermChar = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (isTermChar && start < 0) start = i;
            else if (!isTermChar && start >= 0)
            {
                runs.Add((start, i));
                start = -1;
            }
        }

        var chainStart = 0;
        for (var r = 0; r < runs.Count; r++)
        {
            yield return text[runs[r].Start..runs[r].End].ToLowerInvariant();
            var chainContinues = r + 1 < runs.Count && IsJoint(text, runs[r].End, runs[r + 1].Start);
            if (chainContinues) continue;
            if (r > chainStart) yield return text[runs[chainStart].Start..runs[r].End].ToLowerInvariant();
            chainStart = r + 1;
        }
    }

    /// <summary>The single character between two runs keeps them in one chain: '-', '_', or '.' with a digit on both sides.</summary>
    private static bool IsJoint(string text, int gapStart, int nextStart) =>
        nextStart - gapStart == 1 && text[gapStart] switch
        {
            '-' or '_' => true,
            '.' => char.IsDigit(text[gapStart - 1]) && char.IsDigit(text[nextStart]),
            _ => false,
        };

    /// <summary>FNV-1a, 32 bit: stable across runs and machines (string.GetHashCode is randomized per process).</summary>
    private static uint Hash(string term)
    {
        var hash = 2166136261u;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(term))
            hash = (hash ^ b) * 16777619u;
        return hash;
    }
}
