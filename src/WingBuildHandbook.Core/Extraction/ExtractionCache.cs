using System.Security.Cryptography;
using System.Text;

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
        var file = FileOf(key);

        // Temp file and move: a cancel or crash never leaves a half-written entry.
        var temp = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temp, json, ct);
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public void Remove(string key) => File.Delete(FileOf(key));

    private string FileOf(string key) => Path.Combine(directory, key + ".json");
}
