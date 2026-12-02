using System.Net;
using System.Text.Json;
using FluentAssertions;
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
    public async Task Parses_the_embedding_vectors()
    {
        var result = await Create(Handler()).GenerateAsync(["hello"]);

        result.Should().ContainSingle();
        result[0].Vector.Length.Should().Be(4);
        result[0].Vector.Span[1].Should().BeApproximately(0.1f, 1e-6f);
    }

    [Fact]
    public async Task Request_posts_the_model_and_the_inputs_to_api_embed()
    {
        var handler = Handler();

        await Create(handler).EmbedDocumentsAsync(["doc text"], CancellationToken.None);

        var (request, body) = handler.Calls.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.ToString().Should().Be("http://localhost:11434/api/embed");
        var root = JsonDocument.Parse(body).RootElement;
        root.GetProperty("model").GetString().Should().Be("bge-m3");
        root.GetProperty("input")[0].GetString().Should().Be("doc text");
    }

    [Fact]
    public async Task Queries_and_documents_are_embedded_the_same_way()
    {
        var handler = Handler();
        var generator = Create(handler);

        await generator.EmbedQueryAsync("where is UART2", CancellationToken.None);
        await generator.EmbedDocumentsAsync(["where is UART2"], CancellationToken.None);

        handler.Calls[0].Body.Should().Be(handler.Calls[1].Body);
    }

    [Fact]
    public async Task Batches_inputs_by_batch_size()
    {
        var handler = Handler();

        var result = await Create(handler).EmbedDocumentsAsync(["a", "b", "c", "d", "e"], CancellationToken.None);

        handler.Calls.Should().HaveCount(3);
        result.Should().HaveCount(5);
    }

    [Fact]
    public async Task Endpoint_with_a_trailing_slash_still_reaches_api_embed()
    {
        var handler = Handler();
        var options = new OllamaOptions { Endpoint = "http://ollama:11434/", Dimensions = 4 };

        await Create(handler, options).EmbedQueryAsync("x", CancellationToken.None);

        handler.Calls.Single().Request.RequestUri!.ToString().Should().Be("http://ollama:11434/api/embed");
    }

    [Fact]
    public async Task Non_success_response_throws_with_status_and_body()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"boom\"}", HttpStatusCode.InternalServerError));

        var act = () => Create(handler).EmbedQueryAsync("x", CancellationToken.None);

        var thrown = await act.Should().ThrowAsync<HttpRequestException>();
        thrown.Which.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        thrown.WithMessage("*500*boom*");
        handler.Calls.Should().HaveCount(1);
    }

    [Fact]
    public async Task Missing_model_says_how_to_pull_it()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"model \\\"bge-m3\\\" not found\"}", HttpStatusCode.NotFound));

        var act = () => Create(handler).EmbedQueryAsync("x", CancellationToken.None);

        (await act.Should().ThrowAsync<HttpRequestException>()).WithMessage("*ollama pull bge-m3*");
    }

    [Fact]
    public async Task Wrong_dimensions_name_the_setting_to_fix()
    {
        var act = () => Create(Handler(dimensions: 8)).EmbedQueryAsync("x", CancellationToken.None);

        (await act.Should().ThrowAsync<AdvisorConfigurationException>()).WithMessage("*returned 8 dimensions*Ollama:Dimensions is 4*");
    }

    [Fact]
    public async Task Fewer_embeddings_than_inputs_is_an_error()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"embeddings\":[[0.1,0.2,0.3,0.4]]}"));

        var act = () => Create(handler).EmbedDocumentsAsync(["a", "b"], CancellationToken.None);

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public void Relative_endpoint_throws_clear_error()
    {
        var act = () => new OllamaEmbeddingGenerator(new HttpClient(Handler()), new OllamaOptions { Endpoint = "localhost:11434" });

        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Ollama:Endpoint*");
    }

    [SkippableFact]
    public async Task Real_api_smoke()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("FPV_OLLAMA_TEST") == "1", "set FPV_OLLAMA_TEST=1; needs .\\podman\\ollama.ps1 running with bge-m3 pulled");

        var generator = new OllamaEmbeddingGenerator(new HttpClient(), new OllamaOptions());

        var vector = await generator.EmbedQueryAsync("flight controller UART pinout", CancellationToken.None);

        vector.Length.Should().Be(1024);
    }
}
