namespace WingBuildHandbook.Infrastructure.VectorStore;

public sealed class QdrantOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 6334;
    /// <summary>v2: named dense + sparse vectors. The v1 collection "fpv_docs" has a single unnamed vector and is not readable.</summary>
    public string Collection { get; set; } = "fpv_docs_v2";
    public int VectorSize { get; set; } = 768;
}
