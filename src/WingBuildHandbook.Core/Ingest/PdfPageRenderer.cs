using PDFtoImage;

namespace WingBuildHandbook.Core.Ingest;

public static class PdfPageRenderer
{
#pragma warning disable CA1416 // PDFtoImage targets Windows/Linux/macOS; this app runs on those.
    public static byte[] RenderPng(string pdfPath, int page1Based, int dpi = 150)
    {
        using var output = new MemoryStream();
        Conversion.SavePng(output, File.ReadAllBytes(pdfPath), page: page1Based - 1, options: new RenderOptions(Dpi: dpi));
        return output.ToArray();
    }
#pragma warning restore CA1416
}
