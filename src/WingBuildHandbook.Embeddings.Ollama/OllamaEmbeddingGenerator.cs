using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;
using WingBuildHandbook.Core;

namespace WingBuildHandbook.Embeddings.Ollama;

/// <summary>
/// Text embeddings from a local Ollama server (<c>POST /api/embed</c>), meant for bge-m3. bge-m3 uses the same text for queries
/// and documents, so the <see cref="Core.Embeddings.EmbeddingPurpose"/> is ignored. No retry: the server is local, a failure
/// means it is down or the model is not pulled, and retrying does not help.
/// </summary>
public sealed class OllamaEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly Func<HttpClient> _http;
    private readonly OllamaOptions _options;
    private readonly Uri _endpoint;
    private readonly EmbeddingGeneratorMetadata _metadata;

    public OllamaEmbeddingGenerator(HttpClient http, OllamaOptions options) : this(() => http, options)
    {
    }

    /// <summary>
    /// <paramref name="http"/> is called for every request, so a client from <c>IHttpClientFactory.CreateClient</c> keeps its handler
    /// rotation even though this generator is a singleton. The returned client is not disposed.
    /// </summary>
    public OllamaEmbeddingGenerator(Func<HttpClient> http, OllamaOptions options)
    {
        // "localhost:11434" parses as an absolute URI with the scheme "localhost", so the scheme is checked too.
        if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var baseUri) || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            throw new AdvisorConfigurationException($"Ollama:Endpoint '{options.Endpoint}' is not an http(s) URL (default http://localhost:11434).");

        _http = http;
        _options = options;
        _endpoint = new Uri(baseUri, "/api/embed");
        _metadata = new EmbeddingGeneratorMetadata("ollama", baseUri, options.EmbeddingModel, options.Dimensions);
    }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? generationOptions = null, CancellationToken cancellationToken = default)
    {
        var result = new GeneratedEmbeddings<Embedding<float>>();

        foreach (var batch in values.Chunk(Math.Max(1, _options.BatchSize)))
        {
            var json = await EmbedAsync(batch, cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var embeddings = doc.RootElement.GetProperty("embeddings");
            if (embeddings.GetArrayLength() != batch.Length)
                throw new HttpRequestException($"Ollama returned {embeddings.GetArrayLength()} embeddings for {batch.Length} inputs.");

            foreach (var embedding in embeddings.EnumerateArray())
            {
                var vector = embedding.EnumerateArray().Select(v => v.GetSingle()).ToArray();
                if (vector.Length != _options.Dimensions)
                    throw new AdvisorConfigurationException(
                        $"Ollama model '{_options.EmbeddingModel}' returned {vector.Length} dimensions but Ollama:Dimensions is {_options.Dimensions}. Fix Ollama:Dimensions (bge-m3 is 1024).");
                result.Add(new Embedding<float>(vector));
            }
        }

        return result;
    }

    private async Task<string> EmbedAsync(string[] batch, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = JsonContent.Create(new { model = _options.EmbeddingModel, input = batch }),
        };

        using var response = await _http().SendAsync(request, ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        if (response.IsSuccessStatusCode) return json;

        var hint = response.StatusCode == HttpStatusCode.NotFound
            ? $" Is the model pulled? Run .\\podman\\ollama.ps1 (or: ollama pull {_options.EmbeddingModel})."
            : "";
        throw new HttpRequestException($"Ollama embed failed ({(int)response.StatusCode}): {json}.{hint}", null, response.StatusCode);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is not null ? null
        : serviceType.IsInstanceOfType(this) ? this
        : serviceType == typeof(EmbeddingGeneratorMetadata) ? _metadata
        : null;

    public void Dispose() { }
}
