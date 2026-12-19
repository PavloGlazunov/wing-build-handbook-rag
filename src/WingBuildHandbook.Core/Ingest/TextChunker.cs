using System.Text;

namespace WingBuildHandbook.Core.Ingest;

/// <summary>
/// Paragraph-aware chunker. Packs paragraphs ("\n\n"-separated) greedily up to the size budget,
/// hard-splits oversized paragraphs at whitespace, and prepends the tail of the previous chunk
/// as overlap. Chunks never span pages.
/// </summary>
public sealed class TextChunker(int maxChars = 3200, int overlapChars = 400)
{
    private readonly int _budget = Math.Max(1, maxChars - overlapChars);

    public IReadOnlyList<ChunkText> Chunk(IReadOnlyList<PageText> pages)
    {
        var result = new List<ChunkText>();
        foreach (var page in pages)
        {
            var pieces = PackParagraphs(page.Text);
            for (var i = 0; i < pieces.Count; i++)
            {
                var (piece, startsSection, heading) = pieces[i];
                var text = i == 0 || overlapChars == 0 || startsSection
                    ? piece
                    : OverlapTail(pieces[i - 1].Text) + "\n" + piece;
                result.Add(new ChunkText(text, page.Page, result.Count, heading));
            }
        }
        return result;
    }

    /// <summary>
    /// A markdown heading (vision transcriptions, md guides) starts a new piece so one chunk covers one topic,
    /// e.g. the GPS pads rather than the whole wiring page. A heading with no body yet (a document title) stays
    /// with the section that follows. Each piece carries the heading path in force when it ends, so a piece that opens
    /// a section is labelled with that section and a continuation inherits its parent's.
    /// </summary>
    private List<(string Text, bool StartsSection, string? Heading)> PackParagraphs(string text)
    {
        var pieces = new List<(string, bool, string?)>();
        var current = new StringBuilder();
        var currentStartsSection = false;
        var currentHasBody = false;
        var path = new HeadingPath();

        void Flush(bool nextStartsSection = false)
        {
            if (current.Length > 0) pieces.Add((current.ToString(), currentStartsSection, path.Current));
            current.Clear();
            currentStartsSection = nextStartsSection;
            currentHasBody = false;
        }

        foreach (var raw in text.Split("\n\n"))
        {
            var para = raw.Trim();
            if (para.Length == 0) continue;

            var isHeading = HeadingPath.IsHeading(para);
            if (isHeading && currentHasBody) Flush(nextStartsSection: true);
            if (!isHeading || para.Contains('\n')) currentHasBody = true;

            if (para.Length > _budget)
            {
                Flush();
                path.Enter(para);
                var heading = path.Current;
                pieces.AddRange(HardSplit(para).Select(p => (p, false, heading)));
                currentHasBody = true; // so a heading right after still marks a section start
                continue;
            }

            var needed = current.Length == 0 ? para.Length : current.Length + 2 + para.Length;
            if (needed > _budget) Flush();
            path.Enter(para);
            if (current.Length > 0) current.Append("\n\n");
            current.Append(para);
        }
        Flush();
        return pieces;
    }

    private IEnumerable<string> HardSplit(string para)
    {
        var start = 0;
        while (start < para.Length)
        {
            var remaining = para.Length - start;
            if (remaining <= _budget)
            {
                yield return para[start..].Trim();
                yield break;
            }

            var end = para.LastIndexOf(' ', start + _budget - 1, _budget);
            if (end <= start) end = start + _budget;
            yield return para[start..end].Trim();
            start = end;
        }
    }

    private string OverlapTail(string previous)
    {
        if (previous.Length <= overlapChars) return previous;
        var tail = previous[^overlapChars..];
        var firstSpace = tail.IndexOf(' ');
        return firstSpace >= 0 ? tail[(firstSpace + 1)..] : tail;
    }
}
