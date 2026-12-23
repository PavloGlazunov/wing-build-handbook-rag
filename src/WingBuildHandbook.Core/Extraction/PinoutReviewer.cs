using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UglyToad.PdfPig;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Extraction;

/// <summary>One component with a pinout in the catalog.</summary>
public sealed record ReviewListItem(string ComponentId, string Name, int PadCount, bool Verified);

/// <summary>One datasheet page next to the pads: what the extractor read (vision transcription from the cache, or the text layer / file text).</summary>
/// <param name="Page">1-based PDF page; null for a markdown or text file.</param>
/// <param name="IsPdf">True when the page can be rendered as an image.</param>
public sealed record ReviewPage(string Source, int? Page, bool IsPdf, string Text, bool FromVision);

/// <param name="Version">Identifies the pads as shown; <see cref="PinoutReviewer.SetVerifiedAsync"/> refuses when the file changed since.</param>
/// <param name="SuggestedPage">Index into <paramref name="Pages"/> of the page that names the most pad labels (0 when none does).</param>
public sealed record PinoutReview(string ComponentId, string Name, Pinout Pinout, string Version, IReadOnlyList<ReviewPage> Pages, int SuggestedPage);

public enum VerifyOutcome { Done, UnknownComponent, NoPinout, Stale }

/// <summary>
/// The data behind the verification page: a pinout next to the datasheet pages it was extracted from, and the one write a person's check
/// results in, <c>pinout.verified</c> in the catalog file. Reads the catalog file itself, never a loaded <c>CatalogStore</c>,
/// so it always shows what is on disk. Pages come from the vision cache only: this never calls a model.
/// </summary>
public sealed class PinoutReviewer(DataLayout layout, DiagramDescriber describer)
{
    /// <summary>Same options as <see cref="PinoutPipeline"/>, so a file it wrote is rewritten byte for byte apart from the flag.</summary>
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Components with a pinout, unverified first, then by name.</summary>
    public IReadOnlyList<ReviewListItem> List()
    {
        if (!Directory.Exists(layout.CatalogDir)) return [];
        List<ReviewListItem> items = [];
        foreach (var file in Directory.EnumerateFiles(layout.CatalogDir, "*.json"))
        {
            try
            {
                var component = CatalogJson.Deserialize(File.ReadAllText(file));
                if (component.Pinout is { } pinout) items.Add(new ReviewListItem(component.Id, component.Name, pinout.Pads.Count, pinout.Verified));
            }
            catch (JsonException)
            {
                // A broken file is the catalog loader's error to report; this page lists what it can read.
            }
        }
        return [.. items.OrderBy(i => i.Verified).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public PinoutReview? Load(string componentId)
    {
        if (ReadCatalog(componentId) is not { Root: var root, Component: var component } || component.Pinout is not { } pinout) return null;

        var pages = Pages(component.Id).ToList();
        return new PinoutReview(component.Id, component.Name, pinout, VersionOf(root), pages, SuggestPage(pinout.Pads, pages));
    }

    /// <summary>
    /// The page as a PNG, or null when <paramref name="source"/> is not a PDF of this component or <paramref name="page"/> is out of range.
    /// The file is looked up among the component's own documents, so the caller never names a path.
    /// </summary>
    public byte[]? RenderPage(string componentId, string source, int page)
    {
        var path = Documents(componentId).FirstOrDefault(p =>
            string.Equals(Path.GetFileName(p), source, StringComparison.OrdinalIgnoreCase) && IsPdf(p));
        if (path is null) return null;

        using (var pdf = PdfDocument.Open(path))
        {
            if (page < 1 || page > pdf.NumberOfPages) return null;
        }
        return PdfPageRenderer.RenderPng(path, page);
    }

    /// <summary>
    /// Sets <c>pinout.verified</c>. <paramref name="expectedVersion"/> is the <see cref="PinoutReview.Version"/> the person looked at: if
    /// <c>extract-pinouts --force</c> or an edit changed the pads since, nothing is written and the answer is <see cref="VerifyOutcome.Stale"/>.
    /// </summary>
    public async Task<VerifyOutcome> SetVerifiedAsync(string componentId, bool verified, string expectedVersion, CancellationToken ct)
    {
        if (ReadCatalog(componentId) is not { Root: var root, Path: var path }) return VerifyOutcome.UnknownComponent;
        if (root["pinout"] is not JsonObject pinout) return VerifyOutcome.NoPinout;
        if (!string.Equals(VersionOf(root), expectedVersion, StringComparison.Ordinal)) return VerifyOutcome.Stale;

        // The version is of the pads, not the flag, so verifying the same pads twice is not stale.
        pinout["verified"] = verified;
        await AtomicFile.WriteAllTextAsync(path, root.ToJsonString(Indented), ct);
        return VerifyOutcome.Done;
    }

    /// <summary>
    /// The index of the page that names the most distinct pad labels as whole words (labels under two characters are skipped: "G" is in
    /// every page). A label with separators ("UART1_TX", "SDA/SCL") counts when its parts stand next to each other on the page. The first
    /// page wins a tie, and 0 is the answer when no page names any.
    /// </summary>
    public static int SuggestPage(IReadOnlyList<PinoutPad> pads, IReadOnlyList<ReviewPage> pages)
    {
        // A label is the parts joined, matched against the same join of the page's neighbouring words.
        var labels = pads.Select(p => Words(p.Label)).Where(w => w.Count > 0).ToList();
        var keys = labels.Select(w => string.Concat(w)).Where(k => k.Length >= 2).ToHashSet();
        var longest = labels.Count == 0 ? 1 : labels.Max(w => w.Count);
        var best = 0;
        var bestCount = 0;
        for (var i = 0; i < pages.Count; i++)
        {
            var words = Joins(Words(pages[i].Text), longest);
            var count = keys.Count(words.Contains);
            if (count > bestCount) (best, bestCount) = (i, count);
        }
        return best;
    }

    private IEnumerable<ReviewPage> Pages(string componentId)
    {
        foreach (var path in Documents(componentId))
        {
            var source = Path.GetFileName(path);
            var pdf = IsPdf(path);
            foreach (var page in DocumentLoader.Load(path, DocType.Datasheet, componentId).Pages)
            {
                var vision = pdf && page.Page is { } number ? describer.TryGetCached(path, number) : null;
                yield return new ReviewPage(source, page.Page, pdf, (vision ?? page.Text).Trim(), vision is not null);
            }
        }
    }

    private IEnumerable<string> Documents(string componentId) =>
        layout.EnumerateDocuments()
            .Where(d => d.DocType == DocType.Datasheet && string.Equals(d.ComponentId, componentId, StringComparison.OrdinalIgnoreCase))
            .Select(d => d.Path);

    private CatalogFile? ReadCatalog(string componentId)
    {
        // The id is matched against file names, never joined into a path, so "..\x" finds nothing.
        var path = Directory.Exists(layout.CatalogDir)
            ? Directory.EnumerateFiles(layout.CatalogDir, "*.json").FirstOrDefault(f =>
                string.Equals(Path.GetFileNameWithoutExtension(f), componentId, StringComparison.OrdinalIgnoreCase))
            : null;
        if (path is null) return null;

        // Same leniency as CatalogJson, so a file the catalog loads is a file this opens. The rewrite in SetVerifiedAsync drops comments
        // and trailing commas (git shows it); the pipeline writes neither.
        var text = File.ReadAllText(path);
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        return JsonNode.Parse(text, documentOptions: options) is JsonObject root ? new CatalogFile(path, root, CatalogJson.Deserialize(text)) : null;
    }

    private sealed record CatalogFile(string Path, JsonObject Root, Component Component);

    private static string VersionOf(JsonObject root)
    {
        // Pads only, so setting the flag does not change the version.
        var pads = root["pinout"]?["pads"]?.ToJsonString() ?? "";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(pads)))[..16];
    }

    private static bool IsPdf(string path) => Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>Lower-cased runs of letters and digits, in order.</summary>
    private static List<string> Words(string text)
    {
        List<string> words = [];
        var word = new StringBuilder();
        foreach (var c in text + " ")
        {
            if (char.IsLetterOrDigit(c)) word.Append(char.ToLowerInvariant(c));
            else if (word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }
        return words;
    }

    /// <summary>Every run of 1 to <paramref name="longest"/> neighbouring words, joined without a separator.</summary>
    private static HashSet<string> Joins(List<string> words, int longest)
    {
        HashSet<string> joins = [];
        for (var start = 0; start < words.Count; start++)
        {
            var joined = new StringBuilder();
            for (var n = 0; n < longest && start + n < words.Count; n++)
                joins.Add(joined.Append(words[start + n]).ToString());
        }
        return joins;
    }
}
