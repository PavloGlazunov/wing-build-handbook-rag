using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Embeddings;

namespace WingBuildHandbook.Embeddings.Vertex;

/// <summary>
/// Vertex AI text embeddings over the REST :predict endpoint.
/// The <see cref="EmbeddingPurpose"/> set by <see cref="EmbeddingExtensions"/> becomes the task type
/// (RETRIEVAL_QUERY / RETRIEVAL_DOCUMENT).
/// Transient failures (429, 5xx) are retried with exponential backoff.
/// </summary>
public sealed class VertexEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public const int MaxAttempts = 3;

    private readonly Func<HttpClient> _http;
    private readonly VertexOptions _options;
    private readonly Func<CancellationToken, Task<string>> _accessToken;
    private readonly TimeSpan _retryDelay;
    private readonly Uri _endpoint;
    private readonly EmbeddingGeneratorMetadata _metadata;
    private readonly ILogger _log;

    public VertexEmbeddingGenerator(
        HttpClient http, VertexOptions options, Func<CancellationToken, Task<string>> accessToken, TimeSpan? retryDelay = null, ILogger? logger = null)
        : this(() => http, options, accessToken, retryDelay, logger)
    {
    }

    /// <summary>
    /// <paramref name="http"/> is called for every request, so a client from <c>IHttpClientFactory.CreateClient</c> keeps its handler
    /// rotation (DNS changes are picked up) even though this generator is a singleton. The returned client is not disposed.
    /// </summary>
    public VertexEmbeddingGenerator(
        Func<HttpClient> http, VertexOptions options, Func<CancellationToken, Task<string>> accessToken, TimeSpan? retryDelay = null, ILogger? logger = null)
    {
        _log = logger ?? NullLogger.Instance;
        if (string.IsNullOrWhiteSpace(options.ProjectId))
            throw new AdvisorConfigurationException("Gcp:ProjectId is not configured. Set it in appsettings.json, user secrets (dotnet user-secrets set \"Gcp:ProjectId\" <id>) or the Gcp__ProjectId environment variable.");

        _http = http;
        _options = options;
        _accessToken = accessToken;
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
        _endpoint = new Uri(
            $"https://{options.Location}-aiplatform.googleapis.com/v1/projects/{options.ProjectId}/locations/{options.Location}/publishers/google/models/{options.EmbeddingModel}:predict");
        _metadata = new EmbeddingGeneratorMetadata("gcp.vertex_ai", _endpoint, options.EmbeddingModel, options.OutputDimensionality);
    }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? generationOptions = null, CancellationToken cancellationToken = default)
    {
        var taskType = TaskType(EmbeddingExtensions.PurposeOf(generationOptions));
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

            using var response = await _http().SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) return json;

            var transient = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            if (!transient || attempt >= MaxAttempts)
                throw new HttpRequestException($"Vertex predict failed ({(int)response.StatusCode}) after {attempt} attempt(s): {json}", null, response.StatusCode);

            var delay = RetryDelay(response.Headers, _retryDelay * Math.Pow(2, attempt - 1), DateTimeOffset.UtcNow);
            _log.LogWarning("Vertex predict returned {Status}; retry {Attempt} of {MaxRetries} in {DelayMs} ms",
                (int)response.StatusCode, attempt, MaxAttempts - 1, (long)delay.TotalMilliseconds);
            await Task.Delay(delay, ct);
        }
    }

    /// <summary>The longest a server's Retry-After is obeyed; a longer one is cut to this so an ingest does not hang.</summary>
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long to wait before the next attempt: what the server asked for in Retry-After (seconds or a date), but not
    /// less than the <paramref name="backoff"/> and not more than <see cref="MaxRetryAfter"/>; the backoff when there is no header.
    /// </summary>
    public static TimeSpan RetryDelay(System.Net.Http.Headers.HttpResponseHeaders headers, TimeSpan backoff, DateTimeOffset now)
    {
        var asked = headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - now,
            _ => (TimeSpan?)null,
        };
        if (asked is not { } wait) return backoff;
        return wait > MaxRetryAfter ? MaxRetryAfter : wait < backoff ? backoff : wait;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is not null ? null
        : serviceType.IsInstanceOfType(this) ? this
        : serviceType == typeof(EmbeddingGeneratorMetadata) ? _metadata
        : null;

    public static string TaskType(EmbeddingPurpose purpose) =>
        purpose == EmbeddingPurpose.Query ? "RETRIEVAL_QUERY" : "RETRIEVAL_DOCUMENT";

    public void Dispose() { }
}
