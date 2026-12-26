namespace WingBuildHandbook.Core.VectorStore;

/// <summary>A sparse vector: ascending term indices with their weights.</summary>
public sealed record SparseTerms(uint[] Indices, float[] Values);

/// <summary>
/// Turns text into a sparse vector on the client; Qdrant applies IDF to the stored vectors (<c>Modifier.Idf</c>). Terms are
/// lower-cased runs of letters and digits, so pad names such as TX5 and 4V5 stay whole, which is what dense embeddings blur;
/// hyphen- or underscore-joined identifiers also count as one term.
/// <see cref="EncodeDocument"/> gives the stored side its BM25 term weight (saturating, length-normalized); <see cref="Encode"/>
/// gives the query side the raw term counts. Dot product times IDF is then the BM25 score. Same split as fastembed's <c>Bm25</c>
/// (no stemming or stop words here: the identifiers must stay as written).
/// </summary>
public static class SparseEncoder
{
    /// <summary>BM25 saturation (<c>k1</c>) and length normalization (<c>b</c>), the usual defaults.</summary>
    public const float K1 = 1.2f, B = 0.75f;

    /// <summary>
    /// Length of an average chunk in letter-digit runs, the reference for <see cref="B"/>; mean of the 145 structurally chunked chunks: 162, median 90.
    /// Fixed, not measured per collection: semantic and small-to-big chunks are shorter or longer, so their weights are skewed by the same factor
    /// (a ranking within one chunking mode is not affected much, the numbers in EVALS.md do not transfer between modes).
    /// </summary>
    public const float AverageLength = 160f;

    /// <summary>
    /// Part of <c>IngestPipeline.ContentHash</c>: bump it when the stored sparse vector changes, so the next ingest rebuilds every document
    /// instead of leaving a collection that mixes two weight scales.
    /// </summary>
    public const string Version = "bm25-1";

    /// <summary>Query side: each term weighs its count in the query.</summary>
    public static SparseTerms Encode(string text) => Weigh(text, (count, _) => count);

    /// <summary>Stored side: BM25 term weight <c>tf·(k1+1) / (tf + k1·(1 − b + b·len/avgLen))</c>, so a long chunk does not win on repetition alone.</summary>
    public static SparseTerms EncodeDocument(string text, float averageLength = AverageLength) =>
        Weigh(text, (count, length) => count * (K1 + 1f) / (count + K1 * (1f - B + B * length / averageLength)));

    private static SparseTerms Weigh(string text, Func<float, int, float> weight)
    {
        var counts = new SortedDictionary<uint, int>();
        var length = 0;
        foreach (var (term, isRun) in Terms(text))
        {
            var index = Hash(term);
            counts[index] = counts.GetValueOrDefault(index) + 1;
            // Length is the number of runs, the unit AverageLength was measured in; a chain's whole-identifier term is not extra text.
            if (isRun) length++;
        }
        return new SparseTerms([.. counts.Keys], [.. counts.Values.Select(c => weight(c, length))]);
    }

    /// <summary>
    /// Every run of letters and digits is a term. A chain of runs joined by a single '-' or '_' (or a '.' between digits) also
    /// yields the whole chain as one term, so SAM-M10Q-00B, fw_iterm_throw_limit and 2.4 match as written as well as by their parts.
    /// </summary>
    private static IEnumerable<(string Term, bool IsRun)> Terms(string text)
    {
        List<(int Start, int End)> runs = [];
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
            yield return (text[runs[r].Start..runs[r].End].ToLowerInvariant(), true);
            var chainContinues = r + 1 < runs.Count && IsJoint(text, runs[r].End, runs[r + 1].Start);
            if (chainContinues) continue;
            if (r > chainStart) yield return (text[runs[chainStart].Start..runs[r].End].ToLowerInvariant(), false);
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
