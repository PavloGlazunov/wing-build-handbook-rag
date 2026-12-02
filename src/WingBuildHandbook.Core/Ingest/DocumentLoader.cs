using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace WingBuildHandbook.Core.Ingest;

public static class DocumentLoader
{
    /// <summary>Glyphs smaller than this (points) cannot be read on the page; text that small is hidden, not set.</summary>
    public const double MinVisiblePointSize = 1.5;

    /// <param name="visibleOnly">
    /// For a PDF from an untrusted source: leave out glyphs a reader cannot see (invisible render mode, below
    /// <see cref="MinVisiblePointSize"/>, outside the page's crop box), so hidden text never reaches a model. A scan whose text
    /// layer is invisible then has no text left and its pages go to vision. White-on-white text is not detected.
    /// </param>
    public static LoadedDocument Load(string path, DocType docType, string? componentId, bool visibleOnly = false)
    {
        var pages = Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            ? LoadPdf(path, visibleOnly)
            : [new PageText(null, File.ReadAllText(path))];
        return new LoadedDocument(path, docType, componentId, pages);
    }

    private static List<PageText> LoadPdf(string path, bool visibleOnly)
    {
        // page.Text concatenates glyphs with no separators, which glues diagram labels together
        // ("UART1TX1"). The content-order extractor inserts spaces and line breaks from glyph positions.
        using var pdf = PdfDocument.Open(path);
        return pdf.GetPages().Select(p => new PageText(p.Number, visibleOnly ? VisibleText(p) : ContentOrderTextExtractor.GetText(p))).ToList();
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
