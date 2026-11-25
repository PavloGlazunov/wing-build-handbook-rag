using System.Text;

namespace FpvBuildAdvisor.Core.Ingest;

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
                var text = i == 0 || overlapChars == 0
                    ? pieces[i]
                    : OverlapTail(pieces[i - 1]) + "\n" + pieces[i];
                result.Add(new ChunkText(text, page.Page, result.Count));
            }
        }
        return result;
    }

    private List<string> PackParagraphs(string text)
    {
        var pieces = new List<string>();
        var current = new StringBuilder();

        void Flush()
        {
            if (current.Length > 0) pieces.Add(current.ToString());
            current.Clear();
        }

        foreach (var raw in text.Split("\n\n"))
        {
            var para = raw.Trim();
            if (para.Length == 0) continue;

            if (para.Length > _budget)
            {
                Flush();
                pieces.AddRange(HardSplit(para));
                continue;
            }

            var needed = current.Length == 0 ? para.Length : current.Length + 2 + para.Length;
            if (needed > _budget) Flush();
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
