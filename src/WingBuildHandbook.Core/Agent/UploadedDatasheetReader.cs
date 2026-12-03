using UglyToad.PdfPig;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Agent;

/// <summary>A document the user attached in chat: the components read from it and its pages as text.</summary>
public sealed record UploadedDatasheet(string FileName, IReadOnlyList<Component> Components, IReadOnlyList<DocChunk> Pages);

/// <summary>
/// Reads a PDF attached in chat the way ingest reads a datasheet (PdfPig text, vision for image-only pages), then extracts
/// every component in it. Nothing is written to the catalog or the vector store: the result lives in one conversation.
/// </summary>
public sealed class UploadedDatasheetReader(SpecExtractor extractor, DiagramDescriber describer)
{
    public const long MaxBytes = 20 * 1024 * 1024;
    public const int MaxPages = 40;

    /// <summary>Image-only pages sent to the vision model at most; each one is a paid call (cached by file content).</summary>
    public const int MaxVisionPages = 12;

    /// <param name="takenIds">Ids of components already attached from other files, which the new ones must not reuse.</param>
    public async Task<UploadedDatasheet> ReadAsync(string pdfPath, string fileName, IEnumerable<string>? takenIds, CancellationToken ct)
    {
        // Count the pages before extracting any text: a huge file is refused for the price of opening it.
        int pageCount;
        try
        {
            using var pdf = PdfDocument.Open(pdfPath);
            pageCount = pdf.NumberOfPages;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new InvalidDataException($"{fileName} is not a readable PDF", e);
        }
        if (pageCount > MaxPages)
            throw new InvalidDataException($"{fileName} has {pageCount} pages; at most {MaxPages} are read");

        var document = DocumentLoader.Load(pdfPath, DocType.Datasheet, componentId: null, visibleOnly: true);

        var pages = new List<DocChunk>();
        var visionPages = 0;
        foreach (var page in document.Pages)
        {
            var text = page.Text;
            var docType = DocType.Datasheet;
            if (DiagramDescriber.IsDiagramPage(text) && page.Page is { } number && visionPages < MaxVisionPages)
            {
                text = await describer.DescribeAsync(pdfPath, number, ct);
                docType = DocType.Diagram;
                visionPages++;
            }
            if (!string.IsNullOrWhiteSpace(text)) pages.Add(new DocChunk(text.Trim(), fileName, page.Page, pages.Count, docType, null));
        }
        if (pages.Count == 0) throw new InvalidDataException($"No text could be read from {fileName}");

        var body = string.Join("\n\n", pages.Select(p => $"--- page {p.Page} ---\n{p.Text}"));
        var components = await extractor.ExtractManyAsync(fileName, body, takenIds, ct);
        return new UploadedDatasheet(fileName, components, pages);
    }
}
