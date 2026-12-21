using System.Net;
using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core;
using WingBuildHandbook.Rerank.Tei;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Rerank;

public class TeiRerankerTests
{
    private static readonly TeiOptions Options = new() { Endpoint = "http://localhost:8089", BatchSize = 2 };

    /// <summary>Answers like text-embeddings-inference: results sorted by score, each with the index of its text; score = text length.</summary>
    private static FakeHttpHandler Handler() => new((_, body) =>
    {
        var texts = JsonDocument.Parse(body).RootElement.GetProperty("texts").EnumerateArray().Select(t => t.GetString()!).ToList();
        var results = texts.Select((t, i) => (Index: i, Score: t.Length)).OrderByDescending(r => r.Score)
            .Select(r => $"{{\"index\":{r.Index},\"score\":{r.Score}.5}}");
        return FakeHttpHandler.Json($"[{string.Join(',', results)}]");
    });

    private static TeiReranker Create(FakeHttpHandler handler, TeiOptions? options = null) => new(new HttpClient(handler), options ?? Options);

    [Fact]
    public async Task ScoreAsync_AnswerInDifferentOrder_ScoresFollowPassageOrder()
    {
        // Arrange
        var reranker = Create(Handler());

        // Act
        var scores = await reranker.ScoreAsync("q", ["a", "bbb", "cc"], CancellationToken.None);

        // Assert
        scores.Should().Equal(1.5f, 3.5f, 2.5f);
    }

    [Fact]
    public async Task ScoreAsync_QueryAndPassages_PostsQueryAndTextsToRerankWithTruncation()
    {
        // Arrange
        var handler = Handler();

        // Act
        await Create(handler).ScoreAsync("which UART", ["one", "two"], CancellationToken.None);

        // Assert
        var (request, body) = handler.Calls.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.ToString().Should().Be("http://localhost:8089/rerank");
        var root = JsonDocument.Parse(body).RootElement;
        root.GetProperty("query").GetString().Should().Be("which UART");
        root.GetProperty("texts").EnumerateArray().Select(t => t.GetString()).Should().Equal("one", "two");
        root.GetProperty("truncate").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task ScoreAsync_MorePassagesThanBatchSize_SendsSeveralRequestsAndKeepsPositions()
    {
        // Arrange
        var handler = Handler();

        // Act
        var scores = await Create(handler).ScoreAsync("q", ["a", "bb", "ccc", "dddd", "e"], CancellationToken.None);

        // Assert
        handler.Calls.Should().HaveCount(3);
        scores.Should().Equal(1.5f, 2.5f, 3.5f, 4.5f, 1.5f);
    }

    [Fact]
    public async Task ScoreAsync_NoPassages_MakesNoRequest()
    {
        // Arrange
        var handler = Handler();

        // Act
        var scores = await Create(handler).ScoreAsync("q", [], CancellationToken.None);

        // Assert
        scores.Should().BeEmpty();
        handler.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task ScoreAsync_FailedRequest_ThrowsNamingStatusAndHowToStartContainer()
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"model is loading\"}", HttpStatusCode.ServiceUnavailable));

        // Act
        var act = () => Create(handler).ScoreAsync("q", ["a"], CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<HttpRequestException>())
            .Which.Message.Should().Contain("503").And.Contain("model is loading").And.Contain("rerank.ps1");
    }

    [Fact]
    public async Task IdentityAsync_InfoResponse_NamesModelAndInputLength()
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"model_id\":\"BAAI/bge-reranker-v2-m3\",\"max_input_length\":512,\"max_batch_tokens\":512}"));

        // Act
        var identity = await Create(handler).IdentityAsync(CancellationToken.None);

        // Assert
        identity.Should().Be("tei|BAAI/bge-reranker-v2-m3|512");
        handler.Calls.Single().Request.RequestUri!.ToString().Should().Be("http://localhost:8089/info");
    }

    [Fact]
    public async Task IdentityAsync_ServerNotReady_ThrowsHttpRequestException()
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("", HttpStatusCode.ServiceUnavailable));

        // Act
        var act = () => Create(handler).IdentityAsync(CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<HttpRequestException>()).Which.Message.Should().Contain("503").And.Contain("rerank.ps1");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"error\":\"x\"}")]
    [InlineData("[{\"index\":5,\"score\":1.0},{\"index\":0,\"score\":0.5}]")]
    [InlineData("[{\"index\":0,\"score\":1.0},{\"index\":0,\"score\":0.5}]")]
    public async Task ScoreAsync_AnswerNotMatchingRequest_ThrowsHttpRequestException(string answer)
    {
        // Arrange
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(answer));

        // Act
        var act = () => Create(handler).ScoreAsync("q", ["a", "b"], CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Theory]
    [InlineData("localhost:8089")]
    [InlineData("not a url")]
    public void TeiReranker_EndpointNotHttpUrl_ThrowsAdvisorConfigurationException(string endpoint)
    {
        // Arrange
        var options = new TeiOptions { Endpoint = endpoint };

        // Act
        var act = () => Create(Handler(), options);

        // Assert
        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Rerank:Endpoint*");
    }

    [SkippableFact]
    public async Task ScoreAsync_LiveReranker_PutsRelevantPassageFirst()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("FPV_RERANK_TEST") == "1", "set FPV_RERANK_TEST=1; needs .\\podman\\rerank.ps1 running");
        // Arrange
        var reranker = new TeiReranker(new HttpClient(), new TeiOptions());
        var query = "Which pad powers the servos on the flight controller?";
        var passages = new[]
        {
            "The flight controller has a microSD card slot for blackbox logging.",
            "Servo rail: the Vx pad supplies the servos, 5 V or 7.2 V by jumper.",
            "Firmware is flashed over USB in DFU mode.",
        };

        // Act
        var scores = await reranker.ScoreAsync(query, passages, CancellationToken.None);

        // Assert
        scores.Should().HaveCount(3);
        scores[1].Should().BeGreaterThan(scores[0]).And.BeGreaterThan(scores[2]);
    }
}
