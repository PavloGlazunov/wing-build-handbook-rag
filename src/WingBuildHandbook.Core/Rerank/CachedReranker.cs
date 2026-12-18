using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace WingBuildHandbook.Core.Rerank;

/// <summary>
/// Remembers cross-encoder scores on disk, one small file per (query, passage) pair. A cross-encoder on a CPU takes about a minute
/// per query, so a retrieval eval that is interrupted resumes where it stopped and a repeat run costs nothing. Scores are
/// deterministic for one model and one input length, which is what <paramref name="identity"/> names.
/// </summary>
/// <param name="inner">The reranker that does the real work.</param>
/// <param name="cacheDir">Folder for the cache files; created on first write.</param>
/// <param name="identity">Names the model and its settings (model id, input length); asked once, on first use. A score from another model must never be reused.</param>
public sealed class CachedReranker(IReranker inner, string cacheDir, Func<CancellationToken, Task<string>> identity) : IReranker
{
    private string? _identity;

    public async Task<IReadOnlyList<float>> ScoreAsync(string query, IReadOnlyList<string> passages, CancellationToken ct)
    {
        _identity ??= await identity(ct);

        var scores = new float[passages.Count];
        var missing = new List<int>();
        for (var i = 0; i < passages.Count; i++)
        {
            if (Read(query, passages[i]) is { } cached) scores[i] = cached;
            else missing.Add(i);
        }

        if (missing.Count > 0)
        {
            var fresh = await inner.ScoreAsync(query, missing.Select(i => passages[i]).ToList(), ct);
            if (fresh.Count != missing.Count)
                throw new InvalidOperationException($"Reranker returned {fresh.Count} scores for {missing.Count} passages.");
            for (var n = 0; n < missing.Count; n++)
            {
                scores[missing[n]] = fresh[n];
                Write(query, passages[missing[n]], fresh[n]);
            }
        }

        return scores;
    }

    private string PathFor(string query, string passage) =>
        Path.Combine(cacheDir, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{_identity}\n{query}\n\u0001\n{passage}"))) + ".bin");

    private float? Read(string query, string passage)
    {
        var path = PathFor(query, passage);
        if (!File.Exists(path)) return null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            return bytes.Length == sizeof(float) ? BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes)) : null;
        }
        catch (IOException)
        {
            return null; // unreadable or being written: ask the reranker
        }
    }

    private void Write(string query, string passage, float score)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var path = PathFor(query, passage);
            var bytes = new byte[sizeof(float)];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(score));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        catch (IOException)
        {
            // The cache is only an optimisation; a full disk or a locked file must not fail a search.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
