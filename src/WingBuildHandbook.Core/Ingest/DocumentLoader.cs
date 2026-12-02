using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace WingBuildHandbook.Core.Ingest;

public static class DocumentLoader
{
    public static LoadedDocument Load(string path, DocType docType, string? componentId)
    {
        var pages = Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            ? LoadPdf(path)
            : [new PageText(null, File.ReadAllText(path))];
        return new LoadedDocument(path, docType, componentId, pages);
    }

    private static List<PageText> LoadPdf(string path)
    {
        // page.Text concatenates glyphs with no separators, which glues diagram labels together
        // ("UART1TX1"). The content-order extractor inserts spaces and line breaks from glyph positions.
        using var pdf = PdfDocument.Open(path);
        return pdf.GetPages().Select(p => new PageText(p.Number, ContentOrderTextExtractor.GetText(p))).ToList();
    }
}
