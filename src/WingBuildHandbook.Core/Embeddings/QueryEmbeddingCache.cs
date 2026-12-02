using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;

namespace WingBuildHandbook.Core.Embeddings;

/// <summary>
/// Remembers the embeddings of search queries on disk, so asking the same thing again (a re-run of `eval-retrieval`, the same
/// follow-up in two chats) does not call the embedding service. Documents are passed straight through: ingest has its own
/// check for unchanged documents.
/// </summary>
/// <param name="inner">The generator that does the real work.</param>
/// <param name="cacheDir">Folder for the cache files; created on first write.</param>
/// <param name="identity">Names the model and its settings (provider, model, dimensions): a vector from another model must never be reused.</param>
public sealed class QueryEmbeddingCache(IEmbeddingGenerator<string, Embedding<float>> inner, string cacheDir, string identity)
    : IEmbeddingGenerator<string, Embedding<float>>
{
    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (EmbeddingExtensions.PurposeOf(options) != EmbeddingPurpose.Query)
            return await inner.GenerateAsync(values, options, cancellationToken);

        var texts = values.ToList();
        var vectors = new float[]?[texts.Count];
        var missing = new List<int>();
        for (var i = 0; i < texts.Count; i++)
        {
            vectors[i] = Read(texts[i]);
            if (vectors[i] is null) missing.Add(i);
        }

        if (missing.Count > 0)
        {
            var fresh = await inner.GenerateAsync(missing.Select(i => texts[i]), options, cancellationToken);
            for (var n = 0; n < missing.Count; n++)
            {
                var vector = fresh[n].Vector.ToArray();
                vectors[missing[n]] = vector;
                Write(texts[missing[n]], vector);
            }
        }

        var result = new GeneratedEmbeddings<Embedding<float>>();
        foreach (var vector in vectors) result.Add(new Embedding<float>(vector!));
        return result;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => inner.GetService(serviceType, serviceKey);

    public void Dispose() => inner.Dispose();

    private string PathFor(string text) =>
        Path.Combine(cacheDir, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{identity}\n{text}"))) + ".bin");

    private float[]? Read(string text)
    {
        var path = PathFor(text);
        if (!File.Exists(path)) return null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            return bytes.Length % sizeof(float) == 0 && bytes.Length > 0 ? MemoryMarshal.Cast<byte, float>(bytes).ToArray() : null;
        }
        catch (IOException)
        {
            return null; // unreadable or being written: ask the service
        }
    }

    private void Write(string text, float[] vector)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var path = PathFor(text);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, MemoryMarshal.AsBytes(vector.AsSpan()).ToArray());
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
