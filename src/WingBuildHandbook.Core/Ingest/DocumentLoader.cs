using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using WingBuildHandbook.Core.Ingest.Tables;

namespace WingBuildHandbook.Core.Ingest;

public static class DocumentLoader
{
    /// <summary>Glyphs smaller than this (points) cannot be read on the page; text that small is hidden, not set.</summary>
    public const double MinVisiblePointSize = 1.5;

    /// <param name="tables">
    /// Read tables drawn with rulings as markdown pipe-tables (see <see cref="LatticeDetector"/>), so a row stays together instead of
    /// one cell per line. Text outside the tables is read line by line; a page with no table is read as usual.
    /// </param>
    /// <param name="visibleOnly">
    /// For a PDF from an untrusted source: leave out glyphs a reader cannot see (invisible render mode, below
    /// <see cref="MinVisiblePointSize"/>, outside the page's crop box), so hidden text never reaches a model. A scan whose text
    /// layer is invisible then has no text left and its pages go to vision. White-on-white text is not detected.
    /// </param>
    public static LoadedDocument Load(string path, DocType docType, string? componentId, bool visibleOnly = false, bool tables = false)
    {
        var pages = Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            ? LoadPdf(path, visibleOnly, tables)
            : [new PageText(null, File.ReadAllText(path))];
        return new LoadedDocument(path, docType, componentId, pages);
    }

    private static List<PageText> LoadPdf(string path, bool visibleOnly, bool tables)
    {
        // page.Text concatenates glyphs with no separators, which glues diagram labels together
        // ("UART1TX1"). The content-order extractor inserts spaces and line breaks from glyph positions.
        using var pdf = PdfDocument.Open(path);
        return pdf.GetPages().Select(p => new PageText(p.Number, (tables ? TextWithTables(p, visibleOnly) : null) ?? PlainText(p, visibleOnly))).ToList();
    }

    private static string PlainText(Page page, bool visibleOnly) => visibleOnly ? VisibleText(page) : ContentOrderTextExtractor.GetText(page);

    /// <summary>
    /// The page with its ruled tables as markdown. The text outside the tables keeps the order of the content stream, as
    /// <see cref="ContentOrderTextExtractor"/> reads it (columns stay apart); a table stands where its first word is written.
    /// Hidden glyphs are dropped before any word is built, so they cannot reach a cell. Null when the page has no table.
    /// </summary>
    private static string? TextWithTables(Page page, bool visibleOnly)
    {
        var crop = page.CropBox.Bounds;
        IEnumerable<Letter> letters = visibleOnly ? page.Letters.Where(l => !IsHidden(l, crop)) : page.Letters;
        var words = NearestNeighbourWordExtractor.Instance.GetWords(letters.ToList())
            .Where(w => !string.IsNullOrWhiteSpace(w.Text))
            .Select(w => (Box: new TableWord(w.Text, w.BoundingBox.Left, w.BoundingBox.Bottom, w.BoundingBox.Right, w.BoundingBox.Top), Sequence: w.Letters.Min(l => l.TextSequence)))
            .OrderBy(w => w.Sequence)
            .ToList();

        var found = LatticeDetector.Detect(PdfRulings.Extract(page), words.Select(w => w.Box).ToList());
        if (found.Count == 0) return null;

        var items = found
            .Select(t => (Sequence: words.Where(w => t.Contains(w.Box)).Min(w => w.Sequence), Text: t.ToMarkdown(), IsTable: true))
            .Concat(StreamLines(words.Where(w => !found.Any(t => t.Contains(w.Box)))).Select(l => (l.Sequence, l.Text, IsTable: false)))
            .OrderBy(i => i.Sequence);

        List<string> blocks = [], paragraph = [];
        foreach (var (_, text, isTable) in items)
        {
            if (!isTable)
            {
                paragraph.Add(text);
                continue;
            }
            if (paragraph.Count > 0) blocks.Add(string.Join('\n', paragraph));
            paragraph.Clear();
            blocks.Add(text);
        }
        if (paragraph.Count > 0) blocks.Add(string.Join('\n', paragraph));
        return string.Join("\n\n", blocks);
    }

    /// <summary>Lines of words in stream order: a word joins the line while it sits on the same baseline, to the right and close.</summary>
    private static IEnumerable<(int Sequence, string Text)> StreamLines(IEnumerable<(TableWord Box, int Sequence)> words)
    {
        List<string> line = [];
        var first = 0;
        TableWord previous = default;
        foreach (var (box, sequence) in words)
        {
            var height = box.Top - box.Bottom;
            var continues = Math.Abs(box.CenterY - previous.CenterY) <= height / 2 && box.Left >= previous.Right - 1 && box.Left - previous.Right <= 2 * height;
            if (line.Count > 0 && !continues)
            {
                yield return (first, string.Join(' ', line));
                line.Clear();
            }
            if (line.Count == 0) first = sequence;
            line.Add(box.Text);
            previous = box;
        }
        if (line.Count > 0) yield return (first, string.Join(' ', line));
    }

    /// <summary>The usual text of the page, unless it has hidden glyphs: then the words of the visible ones, line by line.</summary>
    private static string VisibleText(Page page)
    {
        var crop = page.CropBox.Bounds;
        var visible = page.Letters.Where(l => !IsHidden(l, crop)).ToList();
        if (visible.Count == page.Letters.Count) return ContentOrderTextExtractor.GetText(page);

        var words = NearestNeighbourWordExtractor.Instance.GetWords(visible).Where(w => !string.IsNullOrWhiteSpace(w.Text));
        return string.Join('\n', words
            .GroupBy(w => Math.Round(w.BoundingBox.Bottom / 4))
            .OrderByDescending(g => g.Key)
            .Select(g => string.Join(' ', g.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text))));
    }

    private static bool IsHidden(Letter letter, PdfRectangle crop) =>
        letter.RenderingMode is TextRenderingMode.Neither or TextRenderingMode.NeitherClip ||
        letter.PointSize < MinVisiblePointSize ||
        letter.BoundingBox.Right < crop.Left || letter.BoundingBox.Left > crop.Right ||
        letter.BoundingBox.Top < crop.Bottom || letter.BoundingBox.Bottom > crop.Top;
}
