using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.AI;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Embeddings.Ollama;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Embeddings;

public class OllamaEmbeddingGeneratorTests
{
    private static readonly OllamaOptions Options = new() { Endpoint = "http://localhost:11434", EmbeddingModel = "bge-m3", Dimensions = 4, BatchSize = 2 };

    /// <summary>Answers each request with one <paramref name="dimensions"/>-float embedding per input in the request body.</summary>
    private static FakeHttpHandler Handler(int dimensions = 4) => new((_, body) =>
    {
        var count = JsonDocument.Parse(body).RootElement.GetProperty("input").GetArrayLength();
        var vector = "[" + string.Join(',', Enumerable.Range(0, dimensions).Select(i => (i / 10.0).ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]";
        return FakeHttpHandler.Json($"{{\"model\":\"bge-m3\",\"embeddings\":[{string.Join(',', Enumerable.Repeat(vector, count))}]}}");
    });

    private static OllamaEmbeddingGenerator Create(FakeHttpHandler handler, OllamaOptions? options = null) =>
        new(new HttpClient(handler), options ?? Options);

    [Fact]
    public async Task GenerateAsync_SingleInput_ReturnsParsedEmbeddingVector()
    {
        // Arrange
        var generator = Create(Handler());

        // Act
        var result = await generator.GenerateAsync(["hello"]);

        // Assert
        result.Should().ContainSingle();
        result[0].Vector.Length.Should().Be(4);
        result[0].Vector.Span[1].Should().BeApproximately(0.1f, 1e-6f);
    }

    [Fact]
    public async Task EmbedDocumentsAsync_SingleDocument_PostsModelAndInputsToApiEmbed()
    {
        // Arrange
        var handler = Handler();

        // Act
        await Create(handler).EmbedDocumentsAsync(["doc text"], CancellationToken.None);

        // Assert
        var (request, body) = handler.Calls.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.ToString().Should().Be("http://localhost:11434/api/embed");
        var root = JsonDocument.Parse(body).RootElement;
        root.GetProperty("model").GetString().Should().Be("bge-m3");
        root.GetProperty("input")[0].GetString().Should().Be("doc text");
    }

    [Fact]
    public async Task EmbedQueryAsync_QueryAndDocumentWithSameText_SendSameRequestBody()
    {
        // Arrange
        var handler = Handler();
        var generator = Create(handler);

        // Act
        await generator.EmbedQueryAsync("where is UART2", CancellationToken.None);
        await generator.EmbedDocumentsAsync(["where is UART2"], CancellationToken.None);

        // Assert
        handler.Calls[0].Body.Should().Be(handler.Calls[1].Body);
    }

    [Fact]
    public async Task EmbedDocumentsAsync_MoreInputsThanBatchSize_BatchesInputs()
    {
        // Arrange
        var handler = Handler();

        // Act
        var result = await Create(handler).EmbedDocumentsAsync(["a", "b", "c", "d", "e"], CancellationToken.None);

        // Assert
        handler.Calls.Should().HaveCount(3);
        result.Should().HaveCount(5);
    }

    [Fact]
    public async Task EmbedQueryAsync_EndpointWithTrailingSlash_StillReachesApiEmbed()
    {
        // Arrange
        var handler = Handler();
        var options = new OllamaOptions { Endpoint = "http://ollama:11434/", Dimensions = 4 };

        // Act
        await Create(handler, options).EmbedQueryAsync("x", CancellationToken.None);

        // Assert
        handler.Calls.Single().Request.RequestUri!.ToString().Should().Be("http://ollama:11434/api/embed");
    }

    [Fact]
    public async Task EmbedQueryAsync_NonSuccessResponse_ThrowsHttpRequestExceptionWithStatusAndBody()
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"boom\"}", HttpStatusCode.InternalServerError));

        // Act
        var act = () => Create(handler).EmbedQueryAsync("x", CancellationToken.None);

        // Assert
        var thrown = await act.Should().ThrowAsync<HttpRequestException>();
        thrown.Which.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        thrown.WithMessage("*500*boom*");
        handler.Calls.Should().HaveCount(1);
    }

    [Fact]
    public async Task EmbedQueryAsync_ModelNotFound_ThrowsWithPullHint()
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"model \\\"bge-m3\\\" not found\"}", HttpStatusCode.NotFound));

        // Act
        var act = () => Create(handler).EmbedQueryAsync("x", CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<HttpRequestException>()).WithMessage("*ollama pull bge-m3*");
    }

    [Fact]
    public async Task EmbedQueryAsync_WrongDimensions_ThrowsNamingSettingToFix()
    {
        // Arrange
        var handler = Handler(dimensions: 8);

        // Act
        var act = () => Create(handler).EmbedQueryAsync("x", CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<AdvisorConfigurationException>()).WithMessage("*returned 8 dimensions*Ollama:Dimensions is 4*");
    }

    [Fact]
    public async Task EmbedDocumentsAsync_FewerEmbeddingsThanInputs_ThrowsHttpRequestException()
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"embeddings\":[[0.1,0.2,0.3,0.4]]}"));

        // Act
        var act = () => Create(handler).EmbedDocumentsAsync(["a", "b"], CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public void OllamaEmbeddingGenerator_RelativeEndpoint_ThrowsAdvisorConfigurationException()
    {
        // Arrange
        var options = new OllamaOptions { Endpoint = "localhost:11434" };

        // Act
        var act = () => new OllamaEmbeddingGenerator(new HttpClient(Handler()), options);

        // Assert
        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Ollama:Endpoint*");
    }

    [SkippableFact]
    public async Task EmbedQueryAsync_RealOllamaApi_ReturnsBgeM3Vector()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("FPV_OLLAMA_TEST") == "1", "set FPV_OLLAMA_TEST=1; needs .\\podman\\ollama.ps1 running with bge-m3 pulled");
        // Arrange
        var generator = new OllamaEmbeddingGenerator(new HttpClient(), new OllamaOptions());

        // Act
        var vector = await generator.EmbedQueryAsync("flight controller UART pinout", CancellationToken.None);

        // Assert
        vector.Length.Should().Be(1024);
    }

    [Fact]
    public void GetService_Metadata_NamesProviderModelAndDimensions()
    {
        // Arrange
        var generator = new OllamaEmbeddingGenerator(new HttpClient(), new OllamaOptions());

        // Act
        var metadata = generator.GetService<EmbeddingGeneratorMetadata>();

        // Assert
        metadata.Should().NotBeNull();
        metadata!.ProviderName.Should().Be("ollama");
        metadata.DefaultModelId.Should().Be("bge-m3");
        metadata.DefaultModelDimensions.Should().Be(1024);
    }
}
