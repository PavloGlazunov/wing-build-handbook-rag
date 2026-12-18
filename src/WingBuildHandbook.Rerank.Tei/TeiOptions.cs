namespace WingBuildHandbook.Rerank.Tei;

/// <summary>Settings of the local text-embeddings-inference reranker (configuration section <c>Rerank</c>).</summary>
public sealed class TeiOptions
{
    /// <summary>Where <c>.\podman\rerank.ps1</c> publishes the container.</summary>
    public string Endpoint { get; set; } = "http://localhost:8089";

    /// <summary>How many first-stage hits are reranked before the top k is cut.</summary>
    public int Candidates { get; set; } = 30;

    /// <summary>Passages per /rerank request; text-embeddings-inference refuses more than its --max-client-batch-size (default 32).</summary>
    public int BatchSize { get; set; } = 32;
}
