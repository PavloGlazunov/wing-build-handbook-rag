using WingBuildHandbook.Core;

namespace WingBuildHandbook.Infrastructure.Embeddings;

public sealed class EmbeddingOptions
{
    public const string Vertex = "Vertex";
    public const string Ollama = "Ollama";

    /// <summary><see cref="Vertex"/> (default) or <see cref="Ollama"/>, case-insensitive.</summary>
    public string Provider { get; set; } = Vertex;

    /// <summary>The canonical provider name; anything but the known providers is a configuration error.</summary>
    public string Resolve() => Provider?.Trim().ToLowerInvariant() switch
    {
        "vertex" => Vertex,
        "ollama" => Ollama,
        _ => throw new AdvisorConfigurationException($"Embeddings:Provider '{Provider}' is not known. Use '{Vertex}' or '{Ollama}'."),
    };
}
