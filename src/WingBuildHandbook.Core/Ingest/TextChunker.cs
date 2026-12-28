using System.Text;
using WingBuildHandbook.Core.Ingest.Tables;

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
        List<ChunkText> result = [];
        foreach (var page in pages)
        {
            var pieces = PackParagraphs(page.Text);
            for (var i = 0; i < pieces.Count; i++)
            {
                var (piece, startsSection, heading) = pieces[i];
                var tail = i == 0 || overlapChars == 0 || startsSection ? "" : OverlapTail(pieces[i - 1].Text);
                var text = tail.Length == 0 ? piece : tail + "\n" + piece;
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
        List<(string, bool, string?)> pieces = [];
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
                // A table piece repeats the header row, so it starts its own section: no overlap tail is put in front of it.
                var isTable = MarkdownTable.IsTable(para);
                pieces.AddRange((isTable ? SplitTable(para) : HardSplit(para)).Select(p => (p, isTable, heading)));
                currentHasBody = true; // so a heading right after still marks a section start
                currentStartsSection = isTable; // what follows a table must not open with a tail of its rows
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

    /// <summary>
    /// Cuts a pipe-table at row boundaries; every piece starts with the header and separator rows, so a row is never read without its
    /// column names. A single row longer than the budget is kept whole.
    /// </summary>
    private IEnumerable<string> SplitTable(string table)
    {
        var lines = table.Split('\n');
        var header = lines[0] + "\n" + lines[1];
        var piece = new StringBuilder(header);
        var rowsInPiece = 0;
        foreach (var row in lines.Skip(2))
        {
            if (rowsInPiece > 0 && piece.Length + 1 + row.Length > _budget)
            {
                yield return piece.ToString();
                piece.Clear().Append(header);
                rowsInPiece = 0;
            }
            piece.Append('\n').Append(row);
            rowsInPiece++;
        }
        yield return piece.ToString();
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
        var cut = previous.Length - overlapChars;
        var lineStart = previous.LastIndexOf('\n', cut) + 1;
        if (lineStart < previous.Length && previous[lineStart] == '|')
        {
            // The tail would start inside a table row: begin at the next whole row instead (none left: no tail).
            if (lineStart == cut) return previous[cut..];
            var nextRow = previous.IndexOf('\n', cut);
            return nextRow < 0 ? "" : previous[(nextRow + 1)..];
        }

        var tail = previous[cut..];
        var firstSpace = tail.IndexOf(' ');
        return firstSpace >= 0 ? tail[(firstSpace + 1)..] : tail;
    }
}
