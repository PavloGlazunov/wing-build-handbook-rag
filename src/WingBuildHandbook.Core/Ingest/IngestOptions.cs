namespace WingBuildHandbook.Core.Ingest;

/// <param name="DataRoot">Folder holding datasheets/, guides/, catalog/.</param>
/// <param name="ForceCatalog">Re-extract catalog JSON even when the file already exists.</param>
/// <param name="VisionAll">Send every datasheet PDF page through vision, not only image-only ones. Guides are unaffected.</param>
/// <param name="ForceEmbed">Embed and store every document again, even when its chunks match the stored version.</param>
/// <param name="Chunking">How documents are cut into chunks; semantic is an experiment (see <see cref="SemanticChunker"/>).</param>
/// <param name="SemanticPercentile">Cut percentile for <see cref="ChunkingStrategy.Semantic"/>.</param>
/// <param name="ChildChars">Size of the embedded small chunks for <see cref="ChunkingStrategy.SmallToBig"/>.</param>
/// <param name="Tables">Read ruled tables of PDFs as markdown pipe-tables (see <see cref="WingBuildHandbook.Core.Ingest.Tables.LatticeDetector"/>); opt-in until EVALS.md shows a gain.</param>
public sealed record IngestOptions(
    string DataRoot, bool ForceCatalog, bool VisionAll, bool ForceEmbed = false,
    ChunkingStrategy Chunking = ChunkingStrategy.Structural, double SemanticPercentile = 90, int ChildChars = 800,
    bool Tables = false);

public enum ChunkingStrategy
{
    /// <summary>Paragraph and heading aware packing with overlap (<see cref="TextChunker"/>).</summary>
    Structural,
    /// <summary>Cuts where the embedding of the text shifts (<see cref="SemanticChunker"/>).</summary>
    Semantic,
    /// <summary>Structural chunks are cut again into small ones; the small ones are embedded, search returns the structural chunk.</summary>
    SmallToBig,
}

/// <param name="Unchanged">Documents whose chunks matched the stored version, so they were not embedded again.</param>
public sealed record IngestSummary(int Documents, int Chunks, int VisionPages, int CatalogWritten, int Failed = 0, int Unchanged = 0);
