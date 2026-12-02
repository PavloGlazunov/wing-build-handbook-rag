namespace WingBuildHandbook.Infrastructure.Embeddings;

public sealed class VertexOptions
{
    public string ProjectId { get; set; } = "";
    public string Location { get; set; } = "us-central1";
    public string EmbeddingModel { get; set; } = "gemini-embedding-001";
    public int OutputDimensionality { get; set; } = 768;
    /// <summary>Texts per predict request. gemini-embedding-001 accepted 1 at launch; text-embedding-005 allows up to 250.</summary>
    public int BatchSize { get; set; } = 1;
}
