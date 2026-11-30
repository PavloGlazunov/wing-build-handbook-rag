namespace FpvBuildAdvisor.Core.Ingest;

/// <param name="DataRoot">Folder holding datasheets/, guides/, catalog/.</param>
/// <param name="ForceCatalog">Re-extract catalog JSON even when the file already exists.</param>
/// <param name="VisionAll">Send every datasheet PDF page through vision, not only image-only ones. Guides are unaffected.</param>
public sealed record IngestOptions(string DataRoot, bool ForceCatalog, bool VisionAll);

public sealed record IngestSummary(int Documents, int Chunks, int VisionPages, int CatalogWritten, int Failed = 0);

/// <summary>Produces the catalog JSON for one component from its datasheet text. Implemented in Catalog/SpecExtractor.</summary>
public interface ISpecExtractor
{
    Task<string> ExtractJsonAsync(string componentId, string text, CancellationToken ct);
}
