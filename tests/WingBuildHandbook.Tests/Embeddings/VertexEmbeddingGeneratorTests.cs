using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.AI;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Embeddings.Vertex;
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
    public async Task GenerateAsync_SinglePrediction_ReturnsVectorOf768Floats()
    {
        // Arrange
        var generator = Create(Handler());

        // Act
        var result = await generator.GenerateAsync(["hello"]);

        // Assert
        result.Should().ContainSingle();
        result[0].Vector.Length.Should().Be(768);
        result[0].Vector.Span[1].Should().BeApproximately(0.001f, 1e-6f);
    }

    [Fact]
    public async Task EmbedDocumentsAsync_SingleDocument_TargetsModelEndpointAndSetsTaskType()
    {
        // Arrange
        var handler = Handler();

        // Act
        await Create(handler).EmbedDocumentsAsync(["doc text"], CancellationToken.None);

        // Assert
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
    public async Task EmbedQueryAsync_Query_UsesRetrievalQueryTaskType()
    {
        // Arrange
        var handler = Handler();

        // Act
        var vector = await Create(handler).EmbedQueryAsync("where is UART2", CancellationToken.None);

        // Assert
        vector.Length.Should().Be(768);
        JsonDocument.Parse(handler.Calls.Single().Body).RootElement
            .GetProperty("instances")[0].GetProperty("task_type").GetString().Should().Be("RETRIEVAL_QUERY");
    }

    [Fact]
    public async Task EmbedDocumentsAsync_MoreInputsThanBatchSize_BatchesInputs()
    {
        // Arrange
        var handler = Handler();
        var options = new VertexOptions { ProjectId = "p1", BatchSize = 2 };

        // Act
        var result = await Create(handler, options).EmbedDocumentsAsync(["a", "b", "c", "d", "e"], CancellationToken.None);

        // Assert
        handler.Calls.Should().HaveCount(3);
        result.Should().HaveCount(5);
    }

    [Fact]
    public async Task EmbedQueryAsync_NonSuccessResponse_ThrowsHttpRequestExceptionWithBody()
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"quota\"}", System.Net.HttpStatusCode.TooManyRequests));

        // Act
        var act = () => Create(handler).EmbedQueryAsync("x", CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<HttpRequestException>()).WithMessage("*quota*");
    }

    [Fact]
    public void VertexEmbeddingGenerator_EmptyProjectId_ThrowsInvalidOperationException()
    {
        // Arrange
        var options = new VertexOptions { ProjectId = "" };

        // Act
        var act = () => new VertexEmbeddingGenerator(new HttpClient(Handler()), options, _ => Task.FromResult("tok"));

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("*Gcp:ProjectId*");
    }

    [Fact]
    public async Task EmbedQueryAsync_Status429Then503_RetriesThenSucceeds()
    {
        // Arrange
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

        // Act
        var vector = await generator.EmbedQueryAsync("x", CancellationToken.None);

        // Assert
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
    public void RetryDelay_RetryAfterInSeconds_IsObeyedBetweenBackoffAndThirtySeconds(string header, double expectedSeconds)
    {
        // Arrange
        using var response = new HttpResponseMessage();
        response.Headers.TryAddWithoutValidation("Retry-After", header);

        // Act
        var delay = VertexEmbeddingGenerator.RetryDelay(response.Headers, TimeSpan.FromSeconds(1), DateTimeOffset.UtcNow);

        // Assert
        delay.Should().Be(TimeSpan.FromSeconds(expectedSeconds));
    }

    [Fact]
    public void RetryDelay_RetryAfterAsDate_IsCountedFromNow()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        using var response = new HttpResponseMessage();
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(now.AddSeconds(10));

        // Act
        var delay = VertexEmbeddingGenerator.RetryDelay(response.Headers, TimeSpan.FromSeconds(1), now);

        // Assert
        delay.Should().Be(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void RetryDelay_NoRetryAfterHeader_UsesBackoff()
    {
        // Arrange
        using var response = new HttpResponseMessage();

        // Act
        var delay = VertexEmbeddingGenerator.RetryDelay(response.Headers, TimeSpan.FromSeconds(2), DateTimeOffset.UtcNow);

        // Assert
        delay.Should().Be(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task EmbedQueryAsync_Status429OnEveryAttempt_GivesUpAfterThreeAttempts()
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"rate\"}", System.Net.HttpStatusCode.TooManyRequests));

        // Act
        var act = () => Create(handler, retryDelay: TimeSpan.Zero).EmbedQueryAsync("x", CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
        handler.Calls.Should().HaveCount(3);
    }

    [Fact]
    public async Task EmbedQueryAsync_ClientError_DoesNotRetry()
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"bad\"}", System.Net.HttpStatusCode.BadRequest));

        // Act
        var act = () => Create(handler, retryDelay: TimeSpan.Zero).EmbedQueryAsync("x", CancellationToken.None);

        // Assert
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
    public async Task EmbedQueryAsync_RealVertexApi_Returns768DimensionalVector()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("FPV_VERTEX_TEST") == "1", "set FPV_VERTEX_TEST=1 and FPV_GCP_PROJECT; needs ADC");
        // Arrange
        var options = new VertexOptions { ProjectId = Environment.GetEnvironmentVariable("FPV_GCP_PROJECT")! };
        var generator = new VertexEmbeddingGenerator(new HttpClient(), options, GoogleAccessToken.FromAdc());

        // Act
        var vector = await generator.EmbedQueryAsync("flight controller UART pinout", CancellationToken.None);

        // Assert
        vector.Length.Should().Be(768);
    }

    [Fact]
    public void GetService_Metadata_NamesProviderModelAndDimensions()
    {
        // Arrange
        var generator = new VertexEmbeddingGenerator(new HttpClient(), Options, _ => Task.FromResult("tok"));

        // Act
        var metadata = generator.GetService<EmbeddingGeneratorMetadata>();

        // Assert
        metadata.Should().NotBeNull();
        metadata!.ProviderName.Should().Be("gcp.vertex_ai");
        metadata.DefaultModelId.Should().Be(Options.EmbeddingModel);
        metadata.DefaultModelDimensions.Should().Be(Options.OutputDimensionality);
    }
}
