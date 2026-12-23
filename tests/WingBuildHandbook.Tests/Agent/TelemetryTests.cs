using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using FluentAssertions;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.Rerank;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Infrastructure.Claude;
using WingBuildHandbook.Tests.Catalog;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Agent;

public class TelemetryTests
{
    private static readonly ActivitySource TestSource = new("WingBuildHandbook.Tests");

    private static BetaMessage Message(string stopReason, string contentJson) =>
        JsonSerializer.Deserialize<BetaMessage>($$$"""
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-opus-5-5",
             "content":{{{contentJson}}},"stop_reason":"{{{stopReason}}}","stop_sequence":null,
             "usage":{"input_tokens":10,"output_tokens":5,"cache_creation_input_tokens":0,"cache_read_input_tokens":3}}
            """)!;

    /// <summary>
    /// Records the spans of one test only: the listener sees every source in the process, other tests run in parallel, and the spans
    /// of this test are the ones under its own root activity.
    /// </summary>
    private sealed class Recorder : IDisposable
    {
        private readonly ActivityListener _listener;
        private readonly Activity _root;
        private readonly List<Activity> _stopped = [];

        public Recorder()
        {
            _listener = new ActivityListener
            {
                ShouldListenTo = s => s.Name is Telemetry.SourceName or "WingBuildHandbook.Tests",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = a => { lock (_stopped) _stopped.Add(a); },
            };
            ActivitySource.AddActivityListener(_listener);
            _root = TestSource.StartActivity("test")!;
        }

        public List<Activity> Spans
        {
            get { lock (_stopped) return _stopped.Where(a => a.TraceId == _root.TraceId && a != _root).ToList(); }
        }

        public void Dispose()
        {
            _root.Dispose();
            _listener.Dispose();
        }
    }

    private static (AdvisorAgent Agent, AdvisorTools Tools) Agent(Queue<BetaMessage> responses, FakeDocStore? store = null)
    {
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), store ?? new FakeDocStore(), new FakeEmbeddingGenerator());
        return (ClaudeAdvisor.Create(tools, new ClaudeOptions(), (_, _) => Task.FromResult(responses.Dequeue())), tools);
    }

    [Fact]
    public async Task AskAsync_ToolRoundThenAnswer_RecordsTurnChatAndToolSpansWithTokens()
    {
        // Arrange
        using var recorder = new Recorder();
        var (agent, _) = Agent(new Queue<BetaMessage>(
        [
            Message("tool_use", """[{"type":"tool_use","id":"tu_1","name":"get_component","input":{"id":"matek-f405-wte"}}]"""),
            Message("end_turn", """[{"type":"text","text":"Done."}]"""),
        ]));

        // Act
        await agent.AskAsync("q", CancellationToken.None);

        // Assert
        var spans = recorder.Spans;
        var turn = spans.Should().ContainSingle(a => a.OperationName.StartsWith("invoke_agent")).Subject;
        turn.GetTagItem("gen_ai.usage.input_tokens").Should().Be(20L);
        turn.GetTagItem("gen_ai.usage.output_tokens").Should().Be(10L);
        turn.GetTagItem("gen_ai.usage.cache_read.input_tokens").Should().Be(6L);
        turn.GetTagItem("fpv.turn.rounds").Should().Be(2);

        var chats = spans.Where(a => a.GetTagItem("gen_ai.operation.name") as string == "chat").ToList();
        chats.Should().HaveCount(2).And.OnlyContain(a => a.ParentId == turn.Id && a.Kind == ActivityKind.Client);
        chats[0].GetTagItem("gen_ai.provider.name").Should().Be("gcp.vertex_ai");
        chats[0].GetTagItem("gen_ai.usage.input_tokens").Should().Be(10L);
        chats[0].GetTagItem("gen_ai.response.finish_reasons").Should().BeEquivalentTo(new[] { "tool_use" });

        var tool = spans.Should().ContainSingle(a => a.GetTagItem("gen_ai.operation.name") as string == "execute_tool").Subject;
        tool.GetTagItem("gen_ai.tool.name").Should().Be("get_component");
        tool.ParentId.Should().Be(turn.Id, "the chat span ends before the tool runs");
        tool.Status.Should().Be(ActivityStatusCode.Unset);
    }

    [Fact]
    public async Task DispatchAsync_SearchDocs_RecordsHitIdsAndScoresButNotTheQuery()
    {
        // Arrange
        using var recorder = new Recorder();
        var store = new FakeDocStore();
        DocChunk[] chunks = [new("UART2 pads TX2/RX2 for GPS", "f405.pdf", 3, 7, DocType.Datasheet, "matek-f405-wte")];
        await store.UpsertAsync(chunks, [new float[8]], CancellationToken.None);
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), store, new FakeEmbeddingGenerator());

        // Act
        await tools.DispatchAsync("search_docs", JsonDocument.Parse("""{"query":"secret wording","englishQuery":"gps uart","docType":null,"componentId":"matek-f405-wte","topK":3}""").RootElement, CancellationToken.None);

        // Assert
        var retrieval = recorder.Spans.Should().ContainSingle(a => a.OperationName == "retrieval").Subject;
        retrieval.GetTagItem("fpv.search.hits").Should().Be(1);
        retrieval.GetTagItem("fpv.search.hit_ids").Should().BeEquivalentTo(new[] { "f405.pdf#7" });
        retrieval.GetTagItem("fpv.search.hit_scores").Should().BeOfType<double[]>().Which.Should().ContainSingle();
        retrieval.GetTagItem("gen_ai.request.top_k").Should().Be(3);
        retrieval.GetTagItem("fpv.search.component_id").Should().Be("matek-f405-wte");
        retrieval.Tags.Concat(retrieval.TagObjects.Select(t => new KeyValuePair<string, string?>(t.Key, t.Value?.ToString())))
            .Should().NotContain(t => t.Value != null && t.Value.Contains("secret", StringComparison.Ordinal) || t.Value != null && t.Value.Contains("gps uart", StringComparison.Ordinal));
        retrieval.Parent!.OperationName.Should().Be("execute_tool search_docs");
    }

    [Fact]
    public async Task DispatchAsync_ToolFailure_MarksSpanErrorAndUnavailable()
    {
        // Arrange
        using var recorder = new Recorder();
        var store = new FakeDocStore { SearchFailure = new HttpRequestException("down") };
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), store, new FakeEmbeddingGenerator());

        // Act
        await tools.DispatchAsync("search_docs", JsonDocument.Parse("""{"query":"q","englishQuery":null,"docType":null,"componentId":null,"topK":3}""").RootElement, CancellationToken.None);

        // Assert
        var tool = recorder.Spans.Should().ContainSingle(a => a.OperationName == "execute_tool search_docs").Subject;
        tool.Status.Should().Be(ActivityStatusCode.Error);
        tool.GetTagItem("error.type").Should().Be(typeof(HttpRequestException).FullName);
        tool.GetTagItem("fpv.tool.unavailable").Should().Be(true);
    }

    [Fact]
    public async Task DispatchAsync_ErrorResult_MarksSpanError()
    {
        // Arrange
        using var recorder = new Recorder();
        var (_, tools) = Agent(new Queue<BetaMessage>());

        // Act
        await tools.DispatchAsync("get_component", JsonDocument.Parse("""{"id":"no-such-part"}""").RootElement, CancellationToken.None);

        // Assert
        recorder.Spans.Should().ContainSingle(a => a.OperationName == "execute_tool get_component").Which.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task AskAsync_ModelRequestFails_MarksChatAndTurnSpansError()
    {
        // Arrange
        using var recorder = new Recorder();
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), new FakeDocStore(), new FakeEmbeddingGenerator());
        var agent = ClaudeAdvisor.Create(tools, new ClaudeOptions(), (_, _) => throw new HttpRequestException("503"));

        // Act
        var act = () => agent.AskAsync("q", CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
        recorder.Spans.Should().Contain(a => a.GetTagItem("gen_ai.operation.name") as string == "chat" && a.Status == ActivityStatusCode.Error);
        recorder.Spans.Should().ContainSingle(a => a.OperationName.StartsWith("invoke_agent")).Which.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task DispatchAsync_SearchDocs_RecordsEmbeddingsSpanUnderRetrievalWithoutTheText()
    {
        // Arrange
        using var recorder = new Recorder();
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), new FakeDocStore(), new FakeEmbeddingGenerator());

        // Act
        await tools.DispatchAsync("search_docs", JsonDocument.Parse("""{"query":"secret wording","englishQuery":"gps uart","docType":null,"componentId":null,"topK":3}""").RootElement, CancellationToken.None);

        // Assert
        var embed = recorder.Spans.Should().ContainSingle(a => a.GetTagItem("gen_ai.operation.name") as string == "embeddings").Subject;
        embed.GetTagItem("fpv.embed.count").Should().Be(1);
        embed.Kind.Should().Be(ActivityKind.Client);
        embed.Parent!.OperationName.Should().Be("retrieval");
        embed.TagObjects.Select(t => t.Value?.ToString()).Should().NotContain(v => v != null && v.Contains("gps uart", StringComparison.Ordinal));
    }

    private sealed class FixedReranker(Func<IReadOnlyList<float>> scores) : IReranker
    {
        public Task<IReadOnlyList<float>> ScoreAsync(string query, IReadOnlyList<string> passages, CancellationToken ct) => Task.FromResult(scores());
    }

    private static SearchHit[] Hits(int count) =>
        [.. Enumerable.Range(0, count).Select(i => new SearchHit(new DocChunk("text " + i, "a.pdf", 1, i, DocType.Datasheet, null), 0.5f))];

    [Fact]
    public async Task RerankAsync_RecordsSpanWithCandidateCount()
    {
        // Arrange
        using var recorder = new Recorder();

        // Act
        await new FixedReranker(() => [0.1f, 0.9f, 0.5f]).RerankAsync("q", Hits(3), CancellationToken.None);

        // Assert
        var span = recorder.Spans.Should().ContainSingle(a => a.OperationName == "rerank").Subject;
        span.GetTagItem("fpv.rerank.candidates").Should().Be(3);
        span.Status.Should().Be(ActivityStatusCode.Unset);
    }

    [Fact]
    public async Task RerankAsync_ScoreCountMismatch_MarksSpanError()
    {
        // Arrange
        using var recorder = new Recorder();

        // Act
        var act = () => new FixedReranker(() => [0.1f]).RerankAsync("q", Hits(3), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        recorder.Spans.Should().ContainSingle(a => a.OperationName == "rerank").Which.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task AskAsync_RecordsTokenUsageAndDurationMetricsPerRequest()
    {
        // Arrange: a model name no other test uses, because the listener sees the process-wide meter.
        const string model = "metrics-test-model";
        List<(string Instrument, double Value, Dictionary<string, object?> Tags)> measurements = [];
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) => { if (instrument.Meter.Name == Telemetry.SourceName) l.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<long>((i, v, tags, _) => Capture(i, v, tags));
        listener.SetMeasurementEventCallback<double>((i, v, tags, _) => Capture(i, v, tags));
        listener.Start();
        void Capture(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var map = tags.ToArray().ToDictionary(t => t.Key, t => t.Value);
            if (map.GetValueOrDefault("gen_ai.request.model") as string != model) return;
            lock (measurements) measurements.Add((instrument.Name, value, map));
        }

        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), new FakeDocStore(), new FakeEmbeddingGenerator());
        var agent = ClaudeAdvisor.Create(tools, new ClaudeOptions { Model = model },
            (_, _) => Task.FromResult(Message("end_turn", """[{"type":"text","text":"ok"}]""")));

        // Act
        await agent.AskAsync("q", CancellationToken.None);

        // Assert
        lock (measurements)
        {
            var tokens = measurements.Where(m => m.Instrument == "gen_ai.client.token.usage").ToList();
            tokens.Single(m => (string?)m.Tags["gen_ai.token.type"] == "input").Value.Should().Be(10);
            tokens.Single(m => (string?)m.Tags["gen_ai.token.type"] == "output").Value.Should().Be(5);
            tokens.Single(m => (string?)m.Tags["gen_ai.token.type"] == "cache_read").Value.Should().Be(3);
            tokens.Should().NotContain(m => (string?)m.Tags["gen_ai.token.type"] == "cache_write", "a zero count is not recorded");

            var duration = measurements.Should().ContainSingle(m => m.Instrument == "gen_ai.client.operation.duration").Subject;
            duration.Tags["gen_ai.operation.name"].Should().Be("chat");
            duration.Tags["gen_ai.provider.name"].Should().Be("gcp.vertex_ai");
            duration.Tags.Should().NotContainKey("error.type");
        }
    }

    [Fact]
    public async Task AskAsync_ModelRequestFails_DurationMetricCarriesErrorType()
    {
        // Arrange
        const string model = "metrics-test-model-failing";
        List<Dictionary<string, object?>> durations = [];
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) => { if (instrument.Name == "gen_ai.client.operation.duration") l.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            var map = tags.ToArray().ToDictionary(t => t.Key, t => t.Value);
            if (map.GetValueOrDefault("gen_ai.request.model") as string == model) lock (durations) durations.Add(map);
        });
        listener.Start();
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), new FakeDocStore(), new FakeEmbeddingGenerator());
        var agent = ClaudeAdvisor.Create(tools, new ClaudeOptions { Model = model }, (_, _) => throw new HttpRequestException("503"));

        // Act
        var act = () => agent.AskAsync("q", CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
        lock (durations) durations.Should().ContainSingle().Which["error.type"].Should().Be(typeof(HttpRequestException).FullName);
    }

    [Fact]
    public async Task AskAsync_CancelledByCaller_DurationMetricCarriesErrorTypeButSpanIsNotFailed()
    {
        // Arrange
        const string model = "metrics-test-model-cancelled";
        List<Dictionary<string, object?>> durations = [];
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) => { if (instrument.Name == "gen_ai.client.operation.duration") l.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            var map = tags.ToArray().ToDictionary(t => t.Key, t => t.Value);
            if (map.GetValueOrDefault("gen_ai.request.model") as string == model) lock (durations) durations.Add(map);
        });
        listener.Start();
        using var recorder = new Recorder();
        using var cts = new CancellationTokenSource();
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), new FakeDocStore(), new FakeEmbeddingGenerator());
        var agent = ClaudeAdvisor.Create(tools, new ClaudeOptions { Model = model }, (_, _) =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        // Act
        var act = () => agent.AskAsync("q", cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        lock (durations) durations.Should().ContainSingle().Which["error.type"].Should().Be(typeof(OperationCanceledException).FullName);
        recorder.Spans.Where(a => a.GetTagItem("gen_ai.operation.name") as string == "chat" && a.GetTagItem("gen_ai.request.model") as string == model)
            .Should().ContainSingle().Which.Status.Should().NotBe(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task AskAsync_NoListener_StillAnswers()
    {
        // Arrange
        var (agent, _) = Agent(new Queue<BetaMessage>([Message("end_turn", """[{"type":"text","text":"ok"}]""")]));

        // Act
        var answer = await agent.AskAsync("q", CancellationToken.None);

        // Assert
        answer.Should().Be("ok");
    }
}
