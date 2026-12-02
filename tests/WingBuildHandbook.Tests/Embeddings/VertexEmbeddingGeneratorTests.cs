using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.AI;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Infrastructure.Embeddings;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Embeddings;

public class VertexEmbeddingGeneratorTests
{
    private static readonly VertexOptions Options = new()
    {
        ProjectId = "p1",
        Location = "us-central1",
        EmbeddingModel = "gemini-embedding-001",
        OutputDimensionality = 768,
        BatchSize = 1,
    };

    /// <summary>Answers each request with one 768-float prediction per instance in the request body.</summary>
    private static FakeHttpHandler Handler() => new((_, body) =>
    {
        var count = JsonDocument.Parse(body).RootElement.GetProperty("instances").GetArrayLength();
        var values = string.Join(',', Enumerable.Range(0, 768).Select(i => (i / 1000.0).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var predictions = string.Join(',', Enumerable.Repeat($"{{\"embeddings\":{{\"values\":[{values}]}}}}", count));
        return FakeHttpHandler.Json($"{{\"predictions\":[{predictions}]}}");
    });

    private static VertexEmbeddingGenerator Create(FakeHttpHandler handler, VertexOptions? options = null, TimeSpan? retryDelay = null) =>
        new(new HttpClient(handler), options ?? Options, _ => Task.FromResult("tok"), retryDelay);

    [Fact]
    public async Task Generates_768_float_vector_from_predictions()
    {
        var generator = Create(Handler());

        var result = await generator.GenerateAsync(["hello"]);

        result.Should().ContainSingle();
        result[0].Vector.Length.Should().Be(768);
        result[0].Vector.Span[1].Should().BeApproximately(0.001f, 1e-6f);
    }

    [Fact]
    public async Task Request_targets_model_endpoint_and_sets_task_type()
    {
        var handler = Handler();

        await Create(handler).EmbedDocumentsAsync(["doc text"], CancellationToken.None);

        var (request, body) = handler.Calls.Single();
        request.RequestUri!.ToString().Should().Be(
            "https://us-central1-aiplatform.googleapis.com/v1/projects/p1/locations/us-central1/publishers/google/models/gemini-embedding-001:predict");
        request.Headers.Authorization!.Scheme.Should().Be("Bearer");
        request.Headers.Authorization.Parameter.Should().Be("tok");
        var root = JsonDocument.Parse(body).RootElement;
        root.GetProperty("instances")[0].GetProperty("content").GetString().Should().Be("doc text");
        root.GetProperty("instances")[0].GetProperty("task_type").GetString().Should().Be("RETRIEVAL_DOCUMENT");
        root.GetProperty("parameters").GetProperty("outputDimensionality").GetInt32().Should().Be(768);
    }

    [Fact]
    public async Task Query_embedding_uses_retrieval_query_task_type()
    {
        var handler = Handler();

        var vector = await Create(handler).EmbedQueryAsync("where is UART2", CancellationToken.None);

        vector.Length.Should().Be(768);
        JsonDocument.Parse(handler.Calls.Single().Body).RootElement
            .GetProperty("instances")[0].GetProperty("task_type").GetString().Should().Be("RETRIEVAL_QUERY");
    }

    [Fact]
    public async Task Batches_inputs_by_batch_size()
    {
        var handler = Handler();
        var options = new VertexOptions { ProjectId = "p1", BatchSize = 2 };

        var result = await Create(handler, options).EmbedDocumentsAsync(["a", "b", "c", "d", "e"], CancellationToken.None);

        handler.Calls.Should().HaveCount(3);
        result.Should().HaveCount(5);
    }

    [Fact]
    public async Task Non_success_response_throws_with_body()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"quota\"}", System.Net.HttpStatusCode.TooManyRequests));

        var act = () => Create(handler).EmbedQueryAsync("x", CancellationToken.None);

        (await act.Should().ThrowAsync<HttpRequestException>()).WithMessage("*quota*");
    }

    [Fact]
    public void Empty_project_id_throws_clear_error()
    {
        var act = () => new VertexEmbeddingGenerator(new HttpClient(Handler()), new VertexOptions { ProjectId = "" }, _ => Task.FromResult("tok"));

        act.Should().Throw<InvalidOperationException>().WithMessage("*Gcp:ProjectId*");
    }

    [Fact]
    public async Task Retries_on_429_and_5xx_then_succeeds()
    {
        var attempt = 0;
        var good = Handler();
        var handler = new FakeHttpHandler((req, body) => ++attempt switch
        {
            1 => FakeHttpHandler.Json("{\"error\":\"rate\"}", System.Net.HttpStatusCode.TooManyRequests),
            2 => FakeHttpHandler.Json("{\"error\":\"unavailable\"}", System.Net.HttpStatusCode.ServiceUnavailable),
            _ => GoodResponse(body),
        });

        var logger = new ListLogger();
        var generator = new VertexEmbeddingGenerator(new HttpClient(handler), Options, _ => Task.FromResult("tok"), TimeSpan.Zero, logger);

        var vector = await generator.EmbedQueryAsync("x", CancellationToken.None);

        vector.Length.Should().Be(768);
        handler.Calls.Should().HaveCount(3);
        logger.Entries.Select(e => e.Message).Should().Equal(
            "Vertex predict returned 429; retry 1 of 2 in 0 ms",
            "Vertex predict returned 503; retry 2 of 2 in 0 ms");
    }

    [Theory]
    [InlineData("5", 5)]
    [InlineData("0", 1)]
    [InlineData("120", 30)]
    public void Retry_after_in_seconds_is_obeyed_between_the_backoff_and_thirty_seconds(string header, double expectedSeconds)
    {
        using var response = new HttpResponseMessage();
        response.Headers.TryAddWithoutValidation("Retry-After", header);

        var delay = VertexEmbeddingGenerator.RetryDelay(response.Headers, TimeSpan.FromSeconds(1), DateTimeOffset.UtcNow);

        delay.Should().Be(TimeSpan.FromSeconds(expectedSeconds));
    }

    [Fact]
    public void Retry_after_as_a_date_is_counted_from_now()
    {
        var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        using var response = new HttpResponseMessage();
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(now.AddSeconds(10));

        VertexEmbeddingGenerator.RetryDelay(response.Headers, TimeSpan.FromSeconds(1), now).Should().Be(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Without_retry_after_the_backoff_is_used()
    {
        using var response = new HttpResponseMessage();

        VertexEmbeddingGenerator.RetryDelay(response.Headers, TimeSpan.FromSeconds(2), DateTimeOffset.UtcNow).Should().Be(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Gives_up_after_three_attempts()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"rate\"}", System.Net.HttpStatusCode.TooManyRequests));

        var act = () => Create(handler, retryDelay: TimeSpan.Zero).EmbedQueryAsync("x", CancellationToken.None);

        await act.Should().ThrowAsync<HttpRequestException>();
        handler.Calls.Should().HaveCount(3);
    }

    [Fact]
    public async Task Does_not_retry_client_errors()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"bad\"}", System.Net.HttpStatusCode.BadRequest));

        var act = () => Create(handler, retryDelay: TimeSpan.Zero).EmbedQueryAsync("x", CancellationToken.None);

        await act.Should().ThrowAsync<HttpRequestException>();
        handler.Calls.Should().HaveCount(1);
    }

    private static HttpResponseMessage GoodResponse(string body)
    {
        var count = JsonDocument.Parse(body).RootElement.GetProperty("instances").GetArrayLength();
        var values = string.Join(',', Enumerable.Range(0, 768).Select(i => (i / 1000.0).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var predictions = string.Join(',', Enumerable.Repeat($"{{\"embeddings\":{{\"values\":[{values}]}}}}", count));
        return FakeHttpHandler.Json($"{{\"predictions\":[{predictions}]}}");
    }

    [SkippableFact]
    public async Task Real_api_smoke()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("FPV_VERTEX_TEST") == "1", "set FPV_VERTEX_TEST=1 and FPV_GCP_PROJECT; needs ADC");

        var options = new VertexOptions { ProjectId = Environment.GetEnvironmentVariable("FPV_GCP_PROJECT")! };
        var generator = new VertexEmbeddingGenerator(new HttpClient(), options, GoogleAccessToken.FromAdc());

        var vector = await generator.EmbedQueryAsync("flight controller UART pinout", CancellationToken.None);

        vector.Length.Should().Be(768);
    }
}
