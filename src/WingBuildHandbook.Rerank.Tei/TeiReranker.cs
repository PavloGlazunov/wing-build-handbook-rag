using System.Net.Http.Json;
using System.Text.Json;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Rerank;

namespace WingBuildHandbook.Rerank.Tei;

/// <summary>
/// Cross-encoder scores from a local text-embeddings-inference server (<c>POST /rerank</c>), meant for bge-reranker-v2-m3.
/// No retry: the server is local, a failure means it is down or still loading the model.
/// </summary>
public sealed class TeiReranker : IReranker
{
    private readonly Func<HttpClient> _http;
    private readonly TeiOptions _options;
    private readonly Uri _endpoint;

    public TeiReranker(HttpClient http, TeiOptions options) : this(() => http, options)
    {
    }

    /// <summary>
    /// <paramref name="http"/> is called for every request, so a client from <c>IHttpClientFactory.CreateClient</c> keeps its handler
    /// rotation even though this reranker is a singleton. The returned client is not disposed.
    /// </summary>
    public TeiReranker(Func<HttpClient> http, TeiOptions options)
    {
        if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var baseUri) || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            throw new AdvisorConfigurationException($"Rerank:Endpoint '{options.Endpoint}' is not an http(s) URL (default http://localhost:8089).");

        _http = http;
        _options = options;
        _endpoint = new Uri(baseUri, "/rerank");
    }

    /// <summary>
    /// Model id and input length the server runs with (<c>GET /info</c>): what a cached score depends on. The same model cut at 512
    /// tokens scores differently from the same model at 8192.
    /// </summary>
    public async Task<string> IdentityAsync(CancellationToken ct)
    {
        using var response = await _http().GetAsync(new Uri(_endpoint, "/info"), ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"Reranker info failed ({(int)response.StatusCode}): {Preview(json)}. Is the container running? Run .\\podman\\rerank.ps1.", null, response.StatusCode);

        using var doc = JsonDocument.Parse(json);
        var info = doc.RootElement;
        var model = info.TryGetProperty("model_id", out var m) ? m.GetString() : null;
        var length = info.TryGetProperty("max_input_length", out var l) ? l.GetRawText() : "?";
        return $"tei|{model}|{length}";
    }

    public async Task<IReadOnlyList<float>> ScoreAsync(string query, IReadOnlyList<string> passages, CancellationToken ct)
    {
        var scores = new float[passages.Count];
        var batchSize = Math.Max(1, _options.BatchSize);

        for (var start = 0; start < passages.Count; start += batchSize)
        {
            var batch = passages.Skip(start).Take(batchSize).ToArray();
            var json = await RerankAsync(query, batch, ct);

            using var doc = JsonDocument.Parse(json);
            var results = doc.RootElement;
            if (results.ValueKind != JsonValueKind.Array || results.GetArrayLength() != batch.Length)
                throw new HttpRequestException($"Reranker returned an unexpected answer for {batch.Length} passages: {Preview(json)}");

            var seen = new bool[batch.Length];
            foreach (var result in results.EnumerateArray())
            {
                var index = result.GetProperty("index").GetInt32();
                if (index < 0 || index >= batch.Length || seen[index])
                    throw new HttpRequestException($"Reranker returned index {index} for a batch of {batch.Length} passages.");
                seen[index] = true;
                scores[start + index] = result.GetProperty("score").GetSingle();
            }
        }

        return scores;
    }

    private async Task<string> RerankAsync(string query, string[] texts, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = JsonContent.Create(new { query, texts, truncate = true }),
        };

        using var response = await _http().SendAsync(request, ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        if (response.IsSuccessStatusCode) return json;

        throw new HttpRequestException(
            $"Reranker failed ({(int)response.StatusCode}): {Preview(json)}. Is the container running? Run .\\podman\\rerank.ps1.", null, response.StatusCode);
    }

    private static string Preview(string text) => text.Length <= 300 ? text : text[..300] + "…";
}
