namespace WingBuildHandbook.Embeddings.Ollama;

public sealed class OllamaOptions
{
    public string Endpoint { get; set; } = "http://localhost:11434";
    public string EmbeddingModel { get; set; } = "bge-m3";
    /// <summary>Vector length the model returns (bge-m3: 1024). Checked on every response; also sizes the Qdrant collection.</summary>
    public int Dimensions { get; set; } = 1024;
    /// <summary>Texts per /api/embed request.</summary>
    public int BatchSize { get; set; } = 16;
    /// <summary>Qdrant collection for these vectors: a collection holds one vector size, so each provider gets its own.</summary>
    public string Collection { get; set; } = "fpv_docs_bge_m3";
}
