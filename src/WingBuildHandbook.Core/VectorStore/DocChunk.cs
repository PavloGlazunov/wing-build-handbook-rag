using WingBuildHandbook.Core.Ingest;

namespace WingBuildHandbook.Core.VectorStore;

/// <summary>
/// A stored chunk. <see cref="Source"/> is the file name (not full path) the chunk came from.
/// <see cref="Heading"/> only feeds the embedding header at ingest (<c>ChunkHeader</c>); it is not stored.
/// <see cref="Parent"/> is set on a small chunk of a small-to-big index: the text of the section it was cut from, which
/// search returns in its place (<see cref="ParentExpansion"/>).
/// </summary>
public sealed record DocChunk(string Text, string Source, int? Page, int ChunkIndex, DocType DocType, string? ComponentId, string? Heading = null, string? Parent = null)
{
    /// <summary>Stable id from component, file and chunk index, so re-ingesting a document overwrites its points.</summary>
    public Guid PointId() => DeterministicGuid.FromString($"{ComponentId}/{Source}#{ChunkIndex}");
}

public sealed record SearchHit(DocChunk Chunk, float Score);

public enum SearchMode
{
    /// <summary>Embedding similarity only.</summary>
    Dense,
    /// <summary>Embedding similarity and exact-term (sparse) matching, fused with reciprocal rank fusion.</summary>
    Hybrid,
}

/// <summary>
/// A search request. <see cref="Text"/> is the raw query; hybrid mode matches its terms against the chunks, unless
/// <see cref="SparseText"/> is set: that text feeds the sparse side alone, while the dense vector stays the query's.
/// </summary>
public sealed record SearchQuery(
    float[] Dense, string Text, DocType? DocType, string? ComponentId, int TopK, SearchMode Mode = SearchMode.Dense)
{
    public string? SparseText { get; init; }
}
