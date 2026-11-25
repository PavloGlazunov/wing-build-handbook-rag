using UglyToad.PdfPig;

namespace FpvBuildAdvisor.Core.Ingest;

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
        using var pdf = PdfDocument.Open(path);
        return pdf.GetPages().Select(p => new PageText(p.Number, p.Text)).ToList();
    }
}
