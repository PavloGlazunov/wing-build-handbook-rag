namespace WingBuildHandbook.Infrastructure.Embeddings;

/// <summary>What the embeddings in use are: shown in logs and in the CLI output so a run says which model produced its vectors.</summary>
/// <param name="Provider"><see cref="EmbeddingOptions.Vertex"/> or <see cref="EmbeddingOptions.Ollama"/>.</param>
/// <param name="Model">Model name the provider is asked for.</param>
/// <param name="Dimensions">Length of the vectors; also the size of the Qdrant collection.</param>
/// <param name="Target">Where the calls go: the Vertex location or the Ollama endpoint.</param>
/// <param name="Collection">Qdrant collection the vectors are stored in and searched in.</param>
public sealed record EmbeddingInfo(string Provider, string Model, int Dimensions, string Target, string Collection)
{
    public override string ToString() => $"{Provider} {Model}, {Dimensions} dims, {Target}, collection {Collection}";
}
