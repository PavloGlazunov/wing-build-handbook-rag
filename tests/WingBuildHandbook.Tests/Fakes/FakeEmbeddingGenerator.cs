using Microsoft.Extensions.AI;

namespace WingBuildHandbook.Tests.Fakes;

/// <summary>Deterministic 8-dim vectors derived from the text; records every input it was asked to embed.</summary>
public sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public List<string> Inputs { get; } = [];

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        var result = new GeneratedEmbeddings<Embedding<float>>();
        foreach (var text in values)
        {
            Inputs.Add(text);
            var seed = (text.Length % 100) / 100f;
            result.Add(new Embedding<float>(Enumerable.Range(0, 8).Select(i => seed + i).ToArray()));
        }
        return Task.FromResult(result);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() { }
}
