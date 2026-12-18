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
    public async Task Scores_follow_the_order_of_the_passages_not_the_order_of_the_answer()
    {
        var scores = await Create(Handler()).ScoreAsync("q", ["a", "bbb", "cc"], CancellationToken.None);

        scores.Should().Equal(1.5f, 3.5f, 2.5f);
    }

    [Fact]
    public async Task Request_posts_query_and_texts_to_rerank_with_truncation()
    {
        var handler = Handler();

        await Create(handler).ScoreAsync("which UART", ["one", "two"], CancellationToken.None);

        var (request, body) = handler.Calls.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.ToString().Should().Be("http://localhost:8089/rerank");
        var root = JsonDocument.Parse(body).RootElement;
        root.GetProperty("query").GetString().Should().Be("which UART");
        root.GetProperty("texts").EnumerateArray().Select(t => t.GetString()).Should().Equal("one", "two");
        root.GetProperty("truncate").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task More_passages_than_the_batch_size_are_sent_in_several_requests_and_keep_their_positions()
    {
        var handler = Handler();

        var scores = await Create(handler).ScoreAsync("q", ["a", "bb", "ccc", "dddd", "e"], CancellationToken.None);

        handler.Calls.Should().HaveCount(3);
        scores.Should().Equal(1.5f, 2.5f, 3.5f, 4.5f, 1.5f);
    }

    [Fact]
    public async Task No_passages_make_no_request()
    {
        var handler = Handler();

        var scores = await Create(handler).ScoreAsync("q", [], CancellationToken.None);

        scores.Should().BeEmpty();
        handler.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_failed_request_names_the_status_and_how_to_start_the_container()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"error\":\"model is loading\"}", HttpStatusCode.ServiceUnavailable));

        var act = () => Create(handler).ScoreAsync("q", ["a"], CancellationToken.None);

        (await act.Should().ThrowAsync<HttpRequestException>())
            .Which.Message.Should().Contain("503").And.Contain("model is loading").And.Contain("rerank.ps1");
    }

    [Fact]
    public async Task Identity_names_the_model_and_its_input_length_from_info()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("{\"model_id\":\"BAAI/bge-reranker-v2-m3\",\"max_input_length\":512,\"max_batch_tokens\":512}"));

        var identity = await Create(handler).IdentityAsync(CancellationToken.None);

        identity.Should().Be("tei|BAAI/bge-reranker-v2-m3|512");
        handler.Calls.Single().Request.RequestUri!.ToString().Should().Be("http://localhost:8089/info");
    }

    [Fact]
    public async Task Identity_fails_when_the_server_is_not_ready()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("", HttpStatusCode.ServiceUnavailable));

        var act = () => Create(handler).IdentityAsync(CancellationToken.None);

        (await act.Should().ThrowAsync<HttpRequestException>()).Which.Message.Should().Contain("503").And.Contain("rerank.ps1");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"error\":\"x\"}")]
    [InlineData("[{\"index\":5,\"score\":1.0},{\"index\":0,\"score\":0.5}]")]
    [InlineData("[{\"index\":0,\"score\":1.0},{\"index\":0,\"score\":0.5}]")]
    public async Task An_answer_that_does_not_match_the_request_is_an_error(string answer)
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(answer));

        var act = () => Create(handler).ScoreAsync("q", ["a", "b"], CancellationToken.None);

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Theory]
    [InlineData("localhost:8089")]
    [InlineData("not a url")]
    public void An_endpoint_that_is_not_an_http_url_is_a_configuration_error(string endpoint)
    {
        var act = () => Create(Handler(), new TeiOptions { Endpoint = endpoint });

        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Rerank:Endpoint*");
    }

    [SkippableFact]
    public async Task Live_reranker_puts_the_relevant_passage_first()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("FPV_RERANK_TEST") == "1", "set FPV_RERANK_TEST=1; needs .\\podman\\rerank.ps1 running");

        var reranker = new TeiReranker(new HttpClient(), new TeiOptions());
        var scores = await reranker.ScoreAsync(
            "Which pad powers the servos on the flight controller?",
            ["The flight controller has a microSD card slot for blackbox logging.", "Servo rail: the Vx pad supplies the servos, 5 V or 7.2 V by jumper.", "Firmware is flashed over USB in DFU mode."],
            CancellationToken.None);

        scores.Should().HaveCount(3);
        scores[1].Should().BeGreaterThan(scores[0]).And.BeGreaterThan(scores[2]);
    }
}
