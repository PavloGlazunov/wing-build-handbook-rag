using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace FpvBuildAdvisor.Core.Embeddings;

/// <summary>
/// Vertex AI text embeddings over the REST :predict endpoint.
/// The task type (RETRIEVAL_DOCUMENT / RETRIEVAL_QUERY) is read from
/// <see cref="EmbeddingGenerationOptions.AdditionalProperties"/>["taskType"]; see <see cref="EmbeddingExtensions"/>.
/// Transient failures (429, 5xx) are retried with exponential backoff.
/// </summary>
public sealed class VertexEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public const string TaskTypeKey = "taskType";
    public const int MaxAttempts = 3;

    private readonly HttpClient _http;
    private readonly VertexOptions _options;
    private readonly Func<CancellationToken, Task<string>> _accessToken;
    private readonly TimeSpan _retryDelay;
    private readonly Uri _endpoint;

    public VertexEmbeddingGenerator(HttpClient http, VertexOptions options, Func<CancellationToken, Task<string>> accessToken, TimeSpan? retryDelay = null)
    {
        if (string.IsNullOrWhiteSpace(options.ProjectId))
            throw new InvalidOperationException("Gcp:ProjectId is not configured. Set it in appsettings.json, user secrets (dotnet user-secrets set \"Gcp:ProjectId\" <id>) or the Gcp__ProjectId environment variable.");

        _http = http;
        _options = options;
        _accessToken = accessToken;
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
        _endpoint = new Uri(
            $"https://{options.Location}-aiplatform.googleapis.com/v1/projects/{options.ProjectId}/locations/{options.Location}/publishers/google/models/{options.EmbeddingModel}:predict");
    }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? generationOptions = null, CancellationToken cancellationToken = default)
    {
        var taskType = generationOptions?.AdditionalProperties?.TryGetValue(TaskTypeKey, out string? t) == true ? t : "RETRIEVAL_DOCUMENT";
        var result = new GeneratedEmbeddings<Embedding<float>>();

        foreach (var batch in values.Chunk(Math.Max(1, _options.BatchSize)))
        {
            var json = await PredictWithRetryAsync(batch, taskType, cancellationToken);
            using var doc = JsonDocument.Parse(json);
            foreach (var prediction in doc.RootElement.GetProperty("predictions").EnumerateArray())
            {
                var vector = prediction.GetProperty("embeddings").GetProperty("values")
                    .EnumerateArray().Select(v => v.GetSingle()).ToArray();
                result.Add(new Embedding<float>(vector));
            }
        }

        return result;
    }

    private async Task<string> PredictWithRetryAsync(string[] batch, string taskType, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var body = new
            {
                instances = batch.Select(text => new { content = text, task_type = taskType }),
                parameters = new { outputDimensionality = _options.OutputDimensionality },
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint) { Content = JsonContent.Create(body) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _accessToken(ct));

            using var response = await _http.SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) return json;

            var transient = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            if (!transient || attempt >= MaxAttempts)
                throw new HttpRequestException($"Vertex predict failed ({(int)response.StatusCode}) after {attempt} attempt(s): {json}", null, response.StatusCode);

            await Task.Delay(_retryDelay * Math.Pow(2, attempt - 1), ct);
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }
}

public static class EmbeddingExtensions
{
    public static async Task<float[]> EmbedQueryAsync(
        this IEmbeddingGenerator<string, Embedding<float>> generator, string text, CancellationToken ct)
    {
        var embeddings = await generator.GenerateAsync([text], WithTaskType("RETRIEVAL_QUERY"), ct);
        return embeddings[0].Vector.ToArray();
    }

    public static async Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(
        this IEmbeddingGenerator<string, Embedding<float>> generator, IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (texts.Count == 0) return [];
        var embeddings = await generator.GenerateAsync(texts, WithTaskType("RETRIEVAL_DOCUMENT"), ct);
        return embeddings.Select(e => e.Vector.ToArray()).ToList();
    }

    private static EmbeddingGenerationOptions WithTaskType(string taskType) =>
        new() { AdditionalProperties = new AdditionalPropertiesDictionary { [VertexEmbeddingGenerator.TaskTypeKey] = taskType } };
}
