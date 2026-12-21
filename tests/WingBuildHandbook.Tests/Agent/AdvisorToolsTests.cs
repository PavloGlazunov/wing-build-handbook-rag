using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Tests.Catalog;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Agent;

public class AdvisorToolsTests
{
    private readonly FakeDocStore _store = new();
    private readonly FakeEmbeddingGenerator _embedder = new();
    private readonly AdvisorTools _tools;

    public AdvisorToolsTests()
    {
        var chunks = new List<DocChunk>
        {
            new("UART2 pads TX2/RX2 for GPS", "f405.pdf", 3, 0, DocType.Datasheet, "matek-f405-wte"),
            new("4V5 pad is powered from USB too", "f405.pdf", 4, 1, DocType.Diagram, "matek-f405-wte"),
            new("ELRS 900 MHz for long range", "elrs.md", null, 0, DocType.Guide, null),
        };
        _store.UpsertAsync(chunks, chunks.Select(_ => new float[8]).ToList(), CancellationToken.None).Wait();
        _tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), _store, _embedder);
    }

    private async Task<JsonElement> Call(string tool, string inputJson) =>
        JsonDocument.Parse(await _tools.DispatchAsync(tool, JsonDocument.Parse(inputJson).RootElement, CancellationToken.None)).RootElement;

    [Fact]
    public void All_schemas_are_strict_objects_with_every_property_required()
    {
        ToolSchemas.All.Select(t => t.Name).Should().BeEquivalentTo("find_components", "get_component", "check_compatibility", "estimate_build", "size_propulsion", "plan_wiring", "search_docs");

        foreach (var tool in ToolSchemas.All)
        {
            var schema = JsonDocument.Parse(tool.InputSchemaJson).RootElement;
            schema.GetProperty("type").GetString().Should().Be("object", tool.Name);
            schema.GetProperty("additionalProperties").GetBoolean().Should().BeFalse(tool.Name);
            var properties = schema.GetProperty("properties").EnumerateObject().Select(p => p.Name);
            var required = schema.GetProperty("required").EnumerateArray().Select(e => e.GetString());
            required.Should().BeEquivalentTo(properties, tool.Name);
            tool.Description.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public async Task Find_components_returns_matches_with_key_specs()
    {
        var result = await Call("find_components",
            """{"type":"FlightController","nameContains":null,"maxWeightGrams":null,"videoSystem":null,"frequencyBand":null,"protocol":null,"cells":4}""");

        var first = result.GetProperty("results").EnumerateArray().Should().ContainSingle().Subject;
        first.GetProperty("id").GetString().Should().Be("matek-f405-wte");
        first.GetProperty("name").GetString().Should().Be("Matek F405-WTE");
        first.GetProperty("type").GetString().Should().Be("FlightController");
        first.GetProperty("weightGrams").GetDouble().Should().Be(12);
        first.GetProperty("keySpecs").GetString().Should().Contain("6 UART").And.Contain("3–8S");
    }

    [Fact]
    public async Task Find_components_no_match_returns_empty_with_hint()
    {
        var result = await Call("find_components", """{"type":"Servo"}""");

        result.GetProperty("results").GetArrayLength().Should().Be(0);
        result.GetProperty("hint").GetString().Should().Contain("search_docs");
    }

    [Fact]
    public async Task Get_component_returns_full_json_or_error()
    {
        (await Call("get_component", """{"id":"MATEK-M10Q-5883"}""")).GetProperty("protocols").GetArrayLength().Should().Be(2);
        (await Call("get_component", """{"id":"xyz"}""")).GetProperty("error").GetString().Should().Contain("xyz");
    }

    [Fact]
    public async Task Check_compatibility_reports_issues_and_unknown_ids_without_throwing()
    {
        var result = await Call("check_compatibility",
            """{"parts":[{"id":"matek-f405-wte","qty":1},{"id":"matek-m10q-5883","qty":1},{"id":"nope","qty":2}]}""");

        result.GetProperty("unknownIds").EnumerateArray().Select(e => e.GetString()).Should().Equal("nope");
        var issues = result.GetProperty("issues").EnumerateArray().ToList();
        issues.Should().Contain(i => i.GetProperty("rule").GetString() == "protocol.gps-fc" && i.GetProperty("severity").GetString() == "Ok");
        issues.Should().Contain(i => i.GetProperty("rule").GetString() == "uart.count");
    }

    [Fact]
    public async Task Uploaded_components_are_seen_by_the_tools_until_the_conversation_resets()
    {
        var fc = new Component { Id = "upload-stack-flightcontroller", Name = "Stack FC", Type = ComponentType.FlightController, ServoOutputs = 0, MotorOutputs = 4 };
        var page = new DocChunk("Stack FC, 4 motor outputs", "stack.pdf", 1, 0, DocType.Datasheet, null);
        _tools.AddUploaded(new UploadedDatasheet("stack.pdf", [fc], [page]));

        (await Call("get_component", """{"id":"upload-stack-flightcontroller"}""")).GetProperty("name").GetString().Should().Be("Stack FC");
        var check = await Call("check_compatibility", """{"parts":[{"id":"upload-stack-flightcontroller","qty":1}],"platform":"FlyingWing"}""");
        check.GetProperty("unknownIds").GetArrayLength().Should().Be(0);
        check.GetProperty("issues").EnumerateArray()
            .Should().Contain(i => i.GetProperty("rule").GetString() == "platform.outputs" && i.GetProperty("severity").GetString() == "Warn");
        var found = await Call("find_components", """{"type":"FlightController","nameContains":"stack"}""");
        found.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetString()).Should().Contain("upload-stack-flightcontroller");
        _tools.RetrievedChunks.Should().Contain(page);

        _tools.ResetConversation();

        (await Call("get_component", """{"id":"upload-stack-flightcontroller"}""")).TryGetProperty("error", out _).Should().BeTrue();
    }

    [Fact]
    public void Attaching_the_same_file_again_replaces_it_and_another_file_keeps_its_own_components()
    {
        static Component Fc(string id) => new() { Id = id, Name = "Stack FC", Type = ComponentType.FlightController };
        var page = new DocChunk("first", "a.pdf", 1, 0, DocType.Datasheet, null);
        _tools.AddUploaded(new UploadedDatasheet("a.pdf", [Fc("upload-stack-fc-flightcontroller")], [page]));
        _tools.AddUploaded(new UploadedDatasheet("b.pdf", [Fc("upload-stack-fc-flightcontroller-2")], []));

        _tools.UploadedIdsExcept("a.pdf").Should().Equal("upload-stack-fc-flightcontroller-2");

        var again = new DocChunk("second", "a.pdf", 1, 0, DocType.Datasheet, null);
        _tools.AddUploaded(new UploadedDatasheet("A.pdf", [Fc("upload-stack-fc-flightcontroller")], [again]));

        _tools.Uploaded.Select(c => c.Id).Should().BeEquivalentTo("upload-stack-fc-flightcontroller", "upload-stack-fc-flightcontroller-2");
        _tools.RetrievedChunks.Should().Contain(again).And.NotContain(page);
    }

    [Fact]
    public async Task Estimate_build_maps_parts_preset_and_payload()
    {
        var result = await Call("estimate_build",
            """{"parts":[{"id":"matek-f405-wte","qty":1},{"id":"walksnail-avatar-vtx","qty":1}],"payloadG":100,"missionPreset":"Sport","cruiseSpeedKmh":null}""");

        result.GetProperty("totalWeightG").GetDouble().Should().Be(144);
        result.GetProperty("motorCheck").GetString().Should().Be("Unknown");
        result.GetProperty("assumptions").EnumerateArray().Select(a => a.GetString()).Should().Contain(a => a!.Contains("No airframe"));
        result.GetProperty("stallSpeedKmh").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Search_docs_applies_filters_and_records_sources()
    {
        _tools.ResetSources();

        var guides = await Call("search_docs", """{"query":"long range link","docType":"guide","componentId":null,"topK":5}""");
        var diagram = await Call("search_docs", """{"query":"4V5","docType":null,"componentId":"matek-f405-wte","topK":1}""");

        guides.GetProperty("results").EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("source").GetString().Should().Be("elrs.md");
        diagram.GetProperty("results").GetArrayLength().Should().Be(1);
        _tools.LastSources.Should().HaveCount(2);
        _tools.LastSources.Should().Contain(s => s.Source == "elrs.md" && s.Page == null);
    }

    [Fact]
    public async Task Search_docs_searches_the_english_wording_and_keeps_the_users_as_a_fallback()
    {
        await Call("search_docs", """{"query":"куди паяти GPS","englishQuery":"GPS UART pads wiring","docType":null,"componentId":null,"topK":null}""");
        await Call("search_docs", """{"query":"куди паяти GPS","englishQuery":"  ","docType":null,"componentId":null,"topK":null}""");
        await Call("search_docs", """{"query":"4V5 pad"}""");

        _embedder.Inputs.Should().Equal("GPS UART pads wiring", "куди паяти GPS", "4V5 pad");
    }

    [Fact]
    public async Task Search_docs_limits_itself_to_the_one_component_the_question_names()
    {
        _tools.RouteToNamedComponent = true;
        var routed = await Call("search_docs", """{"query":"куди паяти GPS на F405-WTE","englishQuery":"GPS UART pads on the F405-WTE","docType":null,"componentId":null,"topK":10}""");
        var unnamed = await Call("search_docs", """{"query":"long range link","englishQuery":"long range link","docType":null,"componentId":null,"topK":10}""");

        routed.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("componentId").GetString()).Should().OnlyContain(id => id == "matek-f405-wte");
        unnamed.GetProperty("results").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task Search_docs_does_not_route_unless_asked_to()
    {
        var result = await Call("search_docs", """{"query":"GPS on F405-WTE","englishQuery":"GPS on F405-WTE","docType":null,"componentId":null,"topK":10}""");

        result.GetProperty("results").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task Search_docs_keeps_the_filter_the_model_gave_over_the_routed_one()
    {
        _tools.RouteToNamedComponent = true;
        var guides = await Call("search_docs", """{"query":"F405-WTE","englishQuery":"F405-WTE","docType":"guide","componentId":null,"topK":10}""");

        guides.GetProperty("results").EnumerateArray().Should().ContainSingle().Which.GetProperty("source").GetString().Should().Be("elrs.md");
    }

    [Fact]
    public async Task Search_docs_falls_back_to_all_documents_when_the_named_part_has_none()
    {
        _tools.RouteToNamedComponent = true;
        // The catalog knows the GPS module, the store has no documents of it.
        var result = await Call("search_docs", """{"query":"pinout of the M10Q-5883","englishQuery":"M10Q-5883 pinout","docType":null,"componentId":null,"topK":10}""");

        result.GetProperty("results").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public void Search_docs_schema_asks_for_both_wordings()
    {
        var schema = JsonDocument.Parse(ToolSchemas.All.Single(t => t.Name == "search_docs").InputSchemaJson).RootElement;

        schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).Should().Contain(["query", "englishQuery"]);
        schema.GetProperty("properties").GetProperty("englishQuery").GetProperty("type").GetString().Should().Be("string");
    }

    [Fact]
    public async Task Search_docs_default_topK_is_5_and_empty_results_say_so()
    {
        var result = await Call("search_docs", """{"query":"anything","componentId":"unknown-component"}""");

        result.GetProperty("results").GetArrayLength().Should().Be(0);
        result.GetProperty("hint").GetString().Should().Contain("No documents");
    }

    [Fact]
    public async Task Search_docs_clamps_topK_into_a_sane_range()
    {
        var zero = await Call("search_docs", """{"query":"x","topK":0}""");
        var huge = await Call("search_docs", """{"query":"x","topK":100000}""");

        zero.GetProperty("results").GetArrayLength().Should().Be(1);
        huge.GetProperty("results").GetArrayLength().Should().Be(3);
        AdvisorTools.MaxTopK.Should().Be(50);
    }

    [Fact]
    public async Task Unknown_tool_returns_error_json()
    {
        var result = await Call("fly_away", "{}");

        result.GetProperty("error").GetString().Should().Contain("fly_away");
    }

    [Fact]
    public async Task Invalid_enum_in_input_returns_error_not_exception()
    {
        var result = await Call("find_components", """{"type":"Quadcopter"}""");

        result.GetProperty("error").GetString().Should().Contain("Quadcopter");
    }

    [Fact]
    public async Task Failed_tool_is_logged_as_a_warning_with_the_exception()
    {
        var logger = new ListLogger();
        var store = new FakeDocStore { SearchFailure = new IOException("connection refused") };
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), store, new FakeEmbeddingGenerator(), logger);

        await tools.DispatchAsync("search_docs", JsonDocument.Parse("""{"query":"x"}""").RootElement, CancellationToken.None);

        var warning = logger.Entries.Should().ContainSingle(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning).Subject;
        warning.Message.Should().Contain("search_docs");
        warning.Exception.Should().BeOfType<IOException>();
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(IOException))]
    public async Task Unreachable_service_is_flagged_as_unavailable(Type exceptionType)
    {
        _store.SearchFailure = (Exception)Activator.CreateInstance(exceptionType, "down")!;

        var result = await Call("search_docs", """{"query":"x"}""");

        result.GetProperty("error").GetString().Should().Contain("down");
        result.GetProperty("unavailable").GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(429, true)]
    [InlineData(503, true)]
    [InlineData(400, false)]
    [InlineData(401, false)]
    [InlineData(403, false)]
    public void Http_failure_is_unavailable_only_when_transient(int? status, bool expected) =>
        AdvisorTools.IsUnavailable(new HttpRequestException("x", null, (System.Net.HttpStatusCode?)status)).Should().Be(expected);

    [Fact]
    public void Missing_file_is_not_unavailable_but_other_io_failures_are()
    {
        AdvisorTools.IsUnavailable(new FileNotFoundException("x")).Should().BeFalse();
        AdvisorTools.IsUnavailable(new DirectoryNotFoundException("x")).Should().BeFalse();
        AdvisorTools.IsUnavailable(new IOException("x")).Should().BeTrue();
    }

    [Fact]
    public async Task Bad_arguments_are_not_flagged_as_unavailable()
    {
        var result = await Call("find_components", """{"type":"Quadcopter"}""");

        result.TryGetProperty("unavailable", out _).Should().BeFalse();
    }
}
