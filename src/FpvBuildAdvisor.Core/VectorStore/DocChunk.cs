using FpvBuildAdvisor.Core.Ingest;

namespace FpvBuildAdvisor.Core.VectorStore;

/// <summary>A stored chunk. <see cref="Source"/> is the file name (not full path) the chunk came from.</summary>
public sealed record DocChunk(string Text, string Source, int? Page, int ChunkIndex, DocType DocType, string? ComponentId);

public sealed record SearchHit(DocChunk Chunk, float Score);
