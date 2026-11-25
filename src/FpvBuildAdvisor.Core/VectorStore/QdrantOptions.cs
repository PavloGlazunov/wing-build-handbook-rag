namespace FpvBuildAdvisor.Core.VectorStore;

public sealed class QdrantOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 6334;
    public string Collection { get; set; } = "fpv_docs";
    public int VectorSize { get; set; } = 768;
}
