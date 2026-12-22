using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WingBuildHandbook.Core.Extraction;

/// <summary>
/// On-disk memory of what the extraction model answered, so the same document is never paid for twice. The key is a hash of
/// everything that decides the answer: the model (<c>identity</c>), the system prompt, the JSON schema and the document text. The
/// text is what the model reads, so the key follows the file's content, not its name or location; a changed prompt, schema or
/// model is a miss. Only the raw completion is stored. Parsing, the stated-numbers check and id assignment run on every read, so
/// a code change there applies to old entries too. Entries are never deleted except when one turns out unreadable.
/// </summary>
public sealed class ExtractionCache(string directory, string identity)
{
    public string Key(string system, string schema, string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{identity}\n{system}\n{schema}\n{text}")));

    /// <summary>The stored completion, or null when there is none or the file is blank (a truncated write is a miss).</summary>
    public string? TryGet(string key)
    {
        var file = FileOf(key);
        return File.Exists(file) && File.ReadAllText(file) is { } json && !string.IsNullOrWhiteSpace(json) ? json : null;
    }

    /// <summary>Stores a completion that has already been parsed successfully; a blank one is ignored.</summary>
    public async Task PutAsync(string key, string json, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        Directory.CreateDirectory(directory);
        await AtomicFile.WriteAllTextAsync(FileOf(key), json, ct);
    }

    public void Remove(string key) => File.Delete(FileOf(key));

    /// <summary>
    /// Reads the cached completion when there is one, otherwise asks the model; either way the completion goes through
    /// <paramref name="parse"/>. A cached completion that no longer parses (the schema moved on) is dropped and replaced by a fresh
    /// call. A fresh completion is stored only after it parsed, so a bad answer is never replayed. With a null
    /// <paramref name="cache"/> every call goes to the model. With <paramref name="refresh"/> the stored entry is not read: the model
    /// is asked again and a completion that parses replaces the entry, which is how a caller retries an answer that parsed but was wrong.
    /// </summary>
    public static async Task<T> RunAsync<T>(
        ExtractionCache? cache, string system, string schema, string keyText, Func<Task<string>> complete, Func<string, T> parse, string what, CancellationToken ct,
        bool refresh = false)
    {
        var key = cache?.Key(system, schema, keyText);
        if (!refresh && key is not null && cache!.TryGet(key) is { } cached)
        {
            try
            {
                return parse(cached);
            }
            catch (JsonException)
            {
                cache.Remove(key);
            }
        }

        var raw = await complete();
        try
        {
            var result = parse(raw);
            if (key is not null) await cache!.PutAsync(key, raw, ct);
            return result;
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{what} returned invalid JSON: {e.Message}", e);
        }
    }

    private string FileOf(string key) => Path.Combine(directory, key + ".json");
}
