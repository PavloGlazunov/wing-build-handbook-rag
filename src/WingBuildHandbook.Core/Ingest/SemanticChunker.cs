using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using WingBuildHandbook.Core.Embeddings;

namespace WingBuildHandbook.Core.Ingest;

/// <summary>
/// Embedding-based chunker (an experiment next to <see cref="TextChunker"/>). A page is cut into sentence-like units, each unit
/// is embedded, and a chunk ends where the next unit is unusually far from the previous one: its cosine distance is above the
/// given percentile of all adjacent distances in the document. Markdown headings still start a new chunk, chunks never span
/// pages or exceed the size budget, and a chunk shorter than <c>minChunkChars</c> is not cut. Line breaks inside a paragraph
/// are kept, so table rows stay rows. No overlap: a semantic chunk is meant to be self-contained.
/// Costs one embedding call per unit at ingest, so it is for comparing against the structural chunker, not a default.
/// </summary>
public sealed partial class SemanticChunker(
    IEmbeddingGenerator<string, Embedding<float>> embedder, int maxChars = 3200, int minChunkChars = 400, int minUnitChars = 60)
{
    private const int EmbedBatch = 64;

    /// <summary>Fewer adjacent distances than this and no percentile means anything: the document is cut at headings and size only.</summary>
    private const int MinDistances = 4;

    private sealed record Unit(string Text, string Separator, bool StartsSection, string? Heading);

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceEnd();

    /// <param name="percentile">0–100. A cut goes where the distance is above this percentile; 90 cuts at roughly the top tenth of the shifts.</param>
    public async Task<IReadOnlyList<ChunkText>> ChunkAsync(IReadOnlyList<PageText> pages, double percentile, CancellationToken ct)
    {
        var perPage = pages.Select(p => Units(p.Text)).ToList();
        var vectors = await EmbedAsync(perPage.SelectMany(u => u).Select(u => u.Text).ToList(), ct);

        var distances = new List<double[]>(perPage.Count);
        var offset = 0;
        foreach (var units in perPage)
        {
            var d = new double[Math.Max(0, units.Count - 1)];
            for (var i = 0; i < d.Length; i++) d[i] = 1 - Cosine(vectors[offset + i], vectors[offset + i + 1]);
            distances.Add(d);
            offset += units.Count;
        }

        var all = distances.SelectMany(d => d).ToList();
        var threshold = all.Count < MinDistances ? double.PositiveInfinity : Percentile(all, percentile);

        var result = new List<ChunkText>();
        for (var p = 0; p < pages.Count; p++)
        {
            var units = perPage[p];
            var current = new StringBuilder();
            string? heading = null;

            void Flush()
            {
                if (current.Length > 0) result.Add(new ChunkText(current.ToString(), pages[p].Page, result.Count, heading));
                current.Clear();
            }

            for (var i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                var cut = current.Length > 0 && (
                    unit.StartsSection
                    || current.Length + unit.Separator.Length + unit.Text.Length > maxChars
                    || (distances[p][i - 1] > threshold && current.Length >= minChunkChars));
                if (cut) Flush();
                if (current.Length > 0) current.Append(unit.Separator);
                current.Append(unit.Text);
                heading = unit.Heading;
            }
            Flush();
        }
        return result;
    }

    /// <summary>Sentences and lines of a page, each remembering what separated it from the previous one and the heading path it sits under.</summary>
    private List<Unit> Units(string text)
    {
        var path = new HeadingPath();
        var units = new List<Unit>();
        var pendingHeading = new StringBuilder(); // heading-only paragraphs wait for the body they introduce
        var startsSection = false;
        var bodySinceHeading = false;

        foreach (var raw in text.Split("\n\n"))
        {
            var para = raw.Trim();
            if (para.Length == 0) continue;

            var isHeading = HeadingPath.IsHeading(para);
            if (isHeading && bodySinceHeading) startsSection = true;
            path.Enter(para);
            if (isHeading) bodySinceHeading = false;

            if (isHeading && !para.Contains('\n'))
            {
                if (pendingHeading.Length > 0) pendingHeading.Append("\n\n");
                pendingHeading.Append(para);
                continue;
            }

            var lines = para.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            for (var l = 0; l < lines.Length; l++)
            {
                var sentences = SentenceEnd().Split(lines[l]);
                for (var s = 0; s < sentences.Length; s++)
                {
                    var separator = s > 0 ? " " : l > 0 ? "\n" : units.Count > 0 ? "\n\n" : "";
                    var body = sentences[s];
                    if (pendingHeading.Length > 0)
                    {
                        body = pendingHeading + "\n\n" + body;
                        pendingHeading.Clear();
                    }
                    foreach (var piece in HardSplit(body))
                    {
                        units.Add(new Unit(piece, separator, startsSection, path.Current));
                        separator = " ";
                        startsSection = false;
                    }
                }
            }
            bodySinceHeading = true;
        }
        if (pendingHeading.Length > 0) units.Add(new Unit(pendingHeading.ToString(), "\n\n", startsSection, path.Current));
        return MergeShort(units);
    }

    /// <summary>
    /// A unit under <c>minUnitChars</c> (a bare label, a stub line) says too little to embed: it joins the unit after it,
    /// unless that one opens a new section, then it stays as it is.
    /// </summary>
    private List<Unit> MergeShort(List<Unit> units)
    {
        var merged = new List<Unit>(units.Count);
        Unit? carry = null;
        for (var i = 0; i < units.Count; i++)
        {
            var unit = units[i];
            if (carry is not null && unit.StartsSection)
            {
                merged.Add(carry);
                carry = null;
            }
            if (carry is not null)
            {
                unit = new Unit(carry.Text + unit.Separator + unit.Text, carry.Separator, carry.StartsSection || unit.StartsSection, unit.Heading);
                carry = null;
            }
            if (unit.Text.Length < minUnitChars && i < units.Count - 1) carry = unit;
            else merged.Add(unit);
        }
        return merged;
    }

    private IEnumerable<string> HardSplit(string text)
    {
        var start = 0;
        while (text.Length - start > maxChars)
        {
            var end = text.LastIndexOf(' ', start + maxChars - 1, maxChars);
            if (end <= start) end = start + maxChars;
            yield return text[start..end].Trim();
            start = end;
        }
        yield return text[start..].Trim();
    }

    private async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        var vectors = new List<float[]>(texts.Count);
        for (var i = 0; i < texts.Count; i += EmbedBatch)
            vectors.AddRange(await embedder.EmbedDocumentsAsync(texts.Skip(i).Take(EmbedBatch).ToList(), ct));
        return vectors;
    }

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
    }

    /// <summary>Linear interpolation between ranks, like numpy.percentile.</summary>
    private static double Percentile(List<double> values, double percentile)
    {
        var sorted = values.Order().ToList();
        var position = Math.Clamp(percentile, 0, 100) / 100 * (sorted.Count - 1);
        var low = (int)Math.Floor(position);
        var high = Math.Min(low + 1, sorted.Count - 1);
        return sorted[low] + (position - low) * (sorted[high] - sorted[low]);
    }
}
