using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace WingBuildHandbook.Core.Ingest;

/// <summary>
/// Turns an image-only datasheet page into text by rendering it and asking a vision model to transcribe
/// the pinout. Results are cached on disk, keyed by file content and page, so re-ingest never pays twice for the same
/// page, even after the repository moves to another folder.
/// </summary>
public sealed class DiagramDescriber(string cacheDir, Func<byte[], CancellationToken, Task<string>> describe)
{
    /// <summary>Pages with fewer non-whitespace characters than this are treated as diagrams.</summary>
    public const int MinTextChars = 50;

    public const string Prompt =
        "This is a page from a drone flight-controller / peripheral datasheet. Transcribe the pinout diagram as text: " +
        "every pad or pin label, its group (UART n, I2C, power rail, PWM/servo output, etc.), voltage where printed, " +
        "and any wiring notes. List only what is visible; do not infer.";

    /// <summary>SHA-256 of each file's bytes, so the pages of one PDF hash it once; a changed size or write time re-hashes.</summary>
    private static readonly ConcurrentDictionary<(string Path, long Length, DateTime WriteTimeUtc), string> FileHashes = new();

    public async Task<string> DescribeAsync(string pdfPath, int page, CancellationToken ct)
    {
        Directory.CreateDirectory(cacheDir);
        if (ReadCached(pdfPath, page) is { } cached) return cached;

        var png = PdfPageRenderer.RenderPng(pdfPath, page);
        var text = await describe(png, ct);
        // An empty answer is not a transcription; caching it would hide the page from every later run.
        if (!string.IsNullOrWhiteSpace(text)) await WriteCacheAsync(CacheFile(CacheKey(pdfPath, page)), text, ct);
        return text;
    }

    /// <summary>The cached description of a page, or null when it was never described. Never calls the vision model.</summary>
    public string? TryGetCached(string pdfPath, int page) => ReadCached(pdfPath, page);

    /// <summary>Key of a page's description: the file's content hash and the page number, not its path.</summary>
    public static string CacheKey(string pdfPath, int page) =>
        Sha256Hex($"{FileHash(pdfPath)}|{page}");

    /// <summary>
    /// The key used before descriptions were keyed by content (absolute path, page, file length). Still read, so an
    /// existing cache is not paid for again; a hit is copied under the new key.
    /// </summary>
    public static string LegacyCacheKey(string pdfPath, int page)
    {
        var full = Path.GetFullPath(pdfPath);
        // "c:\x" and "C:\x" are the same file but hash differently; shells disagree on the drive letter's case.
        if (full.Length > 1 && full[1] == ':') full = char.ToUpperInvariant(full[0]) + full[1..];
        var length = new FileInfo(full).Length;
        return Sha256Hex($"{full}|{page}|{length}");
    }

    public static bool IsDiagramPage(string pageText) => pageText.Count(c => !char.IsWhiteSpace(c)) < MinTextChars;

    private string? ReadCached(string pdfPath, int page)
    {
        var cacheFile = CacheFile(CacheKey(pdfPath, page));
        if (ReadNonEmpty(cacheFile) is { } cached) return cached;

        // The legacy key does not prove the content is the same (path + length only), so a description is migrated
        // only when it was written after the PDF last changed.
        var legacyFile = CacheFile(LegacyCacheKey(pdfPath, page));
        if (!File.Exists(legacyFile) || File.GetLastWriteTimeUtc(legacyFile) < File.GetLastWriteTimeUtc(pdfPath)) return null;
        if (ReadNonEmpty(legacyFile) is not { } text) return null;
        WriteCache(cacheFile, text);
        return text;
    }

    /// <summary>File text, or null when the file is missing or blank (a truncated write is a miss, not a hit).</summary>
    private static string? ReadNonEmpty(string file) =>
        File.Exists(file) && File.ReadAllText(file) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    // Write to a temp file and move it into place, so a cancel or crash never leaves a half-written cache entry.
    private static async Task WriteCacheAsync(string file, string text, CancellationToken ct)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, text, ct);
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static void WriteCache(string file, string text)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, text);
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private string CacheFile(string key) => Path.Combine(cacheDir, key + ".md");

    private static string FileHash(string path)
    {
        var info = new FileInfo(Path.GetFullPath(path));
        return FileHashes.GetOrAdd((info.FullName, info.Length, info.LastWriteTimeUtc), _ =>
        {
            using var stream = info.OpenRead();
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        });
    }

    private static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
