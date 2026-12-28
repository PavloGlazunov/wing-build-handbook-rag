using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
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
    public void ToolSchemasAll_EveryTool_IsStrictObjectWithAllPropertiesRequired()
    {
        // Arrange
        var tools = ToolSchemas.All;

        // Act
        var names = tools.Select(t => t.Name).ToList();

        // Assert
        names.Should().BeEquivalentTo("find_components", "get_component", "check_compatibility", "estimate_build", "size_propulsion", "plan_wiring", "search_docs");

        foreach (var tool in tools)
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
    public async Task DispatchAsync_FindComponentsWithMatch_ReturnsMatchesWithKeySpecs()
    {
        // Arrange
        const string input = """{"type":"FlightController","nameContains":null,"maxWeightGrams":null,"videoSystem":null,"frequencyBand":null,"protocol":null,"cells":4}""";

        // Act
        var result = await Call("find_components", input);

        // Assert
        var first = result.GetProperty("results").EnumerateArray().Should().ContainSingle().Subject;
        first.GetProperty("id").GetString().Should().Be("matek-f405-wte");
        first.GetProperty("name").GetString().Should().Be("Matek F405-WTE");
        first.GetProperty("type").GetString().Should().Be("FlightController");
        first.GetProperty("weightGrams").GetDouble().Should().Be(12);
        first.GetProperty("keySpecs").GetString().Should().Contain("6 UART").And.Contain("3–8S");
    }

    [Fact]
    public async Task DispatchAsync_FindComponentsNoMatch_ReturnsEmptyResultsWithHint()
    {
        // Arrange
        const string input = """{"type":"Servo"}""";

        // Act
        var result = await Call("find_components", input);

        // Assert
        result.GetProperty("results").GetArrayLength().Should().Be(0);
        result.GetProperty("hint").GetString().Should().Contain("search_docs");
    }

    [Fact]
    public async Task DispatchAsync_GetComponentKnownAndUnknownId_ReturnsFullJsonOrError()
    {
        // Arrange
        const string knownInput = """{"id":"MATEK-M10Q-5883"}""";
        const string unknownInput = """{"id":"xyz"}""";

        // Act
        var known = await Call("get_component", knownInput);
        var unknown = await Call("get_component", unknownInput);

        // Assert
        known.GetProperty("protocols").GetArrayLength().Should().Be(2);
        unknown.GetProperty("error").GetString().Should().Contain("xyz");
    }

    [Fact]
    public async Task DispatchAsync_CheckCompatibilityWithUnknownId_ReportsIssuesAndUnknownIdsWithoutThrowing()
    {
        // Arrange
        const string input = """{"parts":[{"id":"matek-f405-wte","qty":1},{"id":"matek-m10q-5883","qty":1},{"id":"nope","qty":2}]}""";

        // Act
        var result = await Call("check_compatibility", input);

        // Assert
        result.GetProperty("unknownIds").EnumerateArray().Select(e => e.GetString()).Should().Equal("nope");
        var issues = result.GetProperty("issues").EnumerateArray().ToList();
        issues.Should().Contain(i => i.GetProperty("rule").GetString() == "protocol.gps-fc" && i.GetProperty("severity").GetString() == "Ok");
        issues.Should().Contain(i => i.GetProperty("rule").GetString() == "uart.count");
    }

    [Fact]
    public async Task AddUploaded_UploadedComponents_AreSeenByToolsUntilResetConversation()
    {
        // Arrange
        var fc = new Component { Id = "upload-stack-flightcontroller", Name = "Stack FC", Type = ComponentType.FlightController, ServoOutputs = 0, MotorOutputs = 4 };
        var page = new DocChunk("Stack FC, 4 motor outputs", "stack.pdf", 1, 0, DocType.Datasheet, null);

        // Act
        _tools.AddUploaded(new UploadedDatasheet("stack.pdf", [fc], [page]));
        var component = await Call("get_component", """{"id":"upload-stack-flightcontroller"}""");
        var check = await Call("check_compatibility", """{"parts":[{"id":"upload-stack-flightcontroller","qty":1}],"platform":"FlyingWing"}""");
        var found = await Call("find_components", """{"type":"FlightController","nameContains":"stack"}""");
        var retrievedBeforeReset = _tools.RetrievedChunks.ToList();
        _tools.ResetConversation();
        var componentAfterReset = await Call("get_component", """{"id":"upload-stack-flightcontroller"}""");

        // Assert
        component.GetProperty("name").GetString().Should().Be("Stack FC");
        check.GetProperty("unknownIds").GetArrayLength().Should().Be(0);
        check.GetProperty("issues").EnumerateArray()
            .Should().Contain(i => i.GetProperty("rule").GetString() == "platform.outputs" && i.GetProperty("severity").GetString() == "Warn");
        found.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetString()).Should().Contain("upload-stack-flightcontroller");
        retrievedBeforeReset.Should().Contain(page);
        componentAfterReset.TryGetProperty("error", out _).Should().BeTrue();
    }

    [Fact]
    public void AddUploaded_SameFileAttachedAgain_ReplacesItAndKeepsOtherFilesComponents()
    {
        // Arrange
        static Component Fc(string id) => new() { Id = id, Name = "Stack FC", Type = ComponentType.FlightController };
        var page = new DocChunk("first", "a.pdf", 1, 0, DocType.Datasheet, null);
        _tools.AddUploaded(new UploadedDatasheet("a.pdf", [Fc("upload-stack-fc-flightcontroller")], [page]));
        _tools.AddUploaded(new UploadedDatasheet("b.pdf", [Fc("upload-stack-fc-flightcontroller-2")], []));
        var again = new DocChunk("second", "a.pdf", 1, 0, DocType.Datasheet, null);

        // Act
        var idsExceptA = _tools.UploadedIdsExcept("a.pdf").ToList();
        _tools.AddUploaded(new UploadedDatasheet("A.pdf", [Fc("upload-stack-fc-flightcontroller")], [again]));

        // Assert
        idsExceptA.Should().Equal("upload-stack-fc-flightcontroller-2");
        _tools.Uploaded.Select(c => c.Id).Should().BeEquivalentTo("upload-stack-fc-flightcontroller", "upload-stack-fc-flightcontroller-2");
        _tools.RetrievedChunks.Should().Contain(again).And.NotContain(page);
    }

    [Fact]
    public async Task DispatchAsync_EstimateBuild_MapsPartsPresetAndPayload()
    {
        // Arrange
        const string input = """{"parts":[{"id":"matek-f405-wte","qty":1},{"id":"walksnail-avatar-vtx","qty":1}],"payloadG":100,"missionPreset":"Sport","cruiseSpeedKmh":null}""";

        // Act
        var result = await Call("estimate_build", input);

        // Assert
        result.GetProperty("totalWeightG").GetDouble().Should().Be(144);
        result.GetProperty("motorCheck").GetString().Should().Be("Unknown");
        result.GetProperty("assumptions").EnumerateArray().Select(a => a.GetString()).Should().Contain(a => a!.Contains("No airframe"));
        result.GetProperty("stallSpeedKmh").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsWithFilters_AppliesFiltersAndRecordsSources()
    {
        // Arrange
        _tools.ResetSources();

        // Act
        var guides = await Call("search_docs", """{"query":"long range link","docType":"guide","componentId":null,"topK":5}""");
        var diagram = await Call("search_docs", """{"query":"4V5","docType":null,"componentId":"matek-f405-wte","topK":1}""");

        // Assert
        guides.GetProperty("results").EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("source").GetString().Should().Be("elrs.md");
        diagram.GetProperty("results").GetArrayLength().Should().Be(1);
        _tools.LastSources.Should().HaveCount(2);
        _tools.LastSources.Should().Contain(s => s.Source == "elrs.md" && s.Page == null);
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsWithEnglishQuery_EmbedsEnglishWordingAndKeepsUsersAsFallback()
    {
        // Arrange
        const string withEnglish = """{"query":"куди паяти GPS","englishQuery":"GPS UART pads wiring","docType":null,"componentId":null,"topK":null}""";
        const string blankEnglish = """{"query":"куди паяти GPS","englishQuery":"  ","docType":null,"componentId":null,"topK":null}""";
        const string withoutEnglish = """{"query":"4V5 pad"}""";

        // Act
        await Call("search_docs", withEnglish);
        await Call("search_docs", blankEnglish);
        await Call("search_docs", withoutEnglish);

        // Assert
        _embedder.Inputs.Should().Equal("GPS UART pads wiring", "куди паяти GPS", "4V5 pad");
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsWithRoutingOn_LimitsToTheOneComponentTheQuestionNames()
    {
        // Arrange
        _tools.RouteToNamedComponent = true;

        // Act
        var routed = await Call("search_docs", """{"query":"куди паяти GPS на F405-WTE","englishQuery":"GPS UART pads on the F405-WTE","docType":null,"componentId":null,"topK":10}""");
        var unnamed = await Call("search_docs", """{"query":"long range link","englishQuery":"long range link","docType":null,"componentId":null,"topK":10}""");

        // Assert
        routed.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("componentId").GetString()).Should().OnlyContain(id => id == "matek-f405-wte");
        unnamed.GetProperty("results").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsWithRoutingOff_DoesNotRoute()
    {
        // Arrange
        const string input = """{"query":"GPS on F405-WTE","englishQuery":"GPS on F405-WTE","docType":null,"componentId":null,"topK":10}""";

        // Act
        var result = await Call("search_docs", input);

        // Assert
        result.GetProperty("results").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsWithModelGivenFilter_KeepsItOverTheRoutedComponent()
    {
        // Arrange
        _tools.RouteToNamedComponent = true;

        // Act
        var guides = await Call("search_docs", """{"query":"F405-WTE","englishQuery":"F405-WTE","docType":"guide","componentId":null,"topK":10}""");

        // Assert
        guides.GetProperty("results").EnumerateArray().Should().ContainSingle().Which.GetProperty("source").GetString().Should().Be("elrs.md");
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsWhenNamedPartHasNoDocuments_FallsBackToAllDocuments()
    {
        // Arrange
        _tools.RouteToNamedComponent = true;
        // The catalog knows the GPS module, the store has no documents of it.
        const string input = """{"query":"pinout of the M10Q-5883","englishQuery":"M10Q-5883 pinout","docType":null,"componentId":null,"topK":10}""";

        // Act
        var result = await Call("search_docs", input);

        // Assert
        result.GetProperty("results").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsNamingAPartWithoutResults_AddsACoverageHint()
    {
        // Arrange: the catalog knows the GPS module, the store has only the board's pages and a guide.
        const string input = """{"query":"GPS M10Q-5883 на F405-WTE","englishQuery":"GPS M10Q-5883 on the F405-WTE","docType":null,"componentId":null,"topK":10}""";

        // Act
        var result = await Call("search_docs", input);

        // Assert
        var coverage = result.GetProperty("coverage");
        coverage.GetProperty("complete").GetBoolean().Should().BeFalse();
        coverage.GetProperty("missingComponentIds").EnumerateArray().Select(e => e.GetString()).Should().Equal("matek-m10q-5883");
        coverage.GetProperty("hint").GetString().Should().Contain("componentId");
        result.GetProperty("results").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsWhenEveryNamedPartHasResults_HasNoCoverageProperty()
    {
        // Arrange
        const string input = """{"query":"GPS on F405-WTE","englishQuery":"GPS UART pads on the F405-WTE","docType":null,"componentId":null,"topK":10}""";

        // Act
        var result = await Call("search_docs", input);

        // Assert
        result.TryGetProperty("coverage", out _).Should().BeFalse();
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsRepeatedWithComponentId_HasNoCoverageProperty()
    {
        // Arrange: the second search of the decomposition, one part with its id; a part without documents ends in the empty-result hint.
        const string input = """{"query":"M10Q-5883 pinout","englishQuery":"M10Q-5883 pinout","docType":null,"componentId":"matek-m10q-5883","topK":10}""";

        // Act
        var result = await Call("search_docs", input);

        // Assert
        result.TryGetProperty("coverage", out _).Should().BeFalse();
        result.GetProperty("hint").GetString().Should().Contain("not be ingested");
    }

    [Fact]
    public void ToolSchemasAll_SearchDocsSchema_RequiresQueryAndEnglishQuery()
    {
        // Arrange
        var searchDocs = ToolSchemas.All.Single(t => t.Name == "search_docs");

        // Act
        var schema = JsonDocument.Parse(searchDocs.InputSchemaJson).RootElement;

        // Assert
        schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).Should().Contain(["query", "englishQuery"]);
        schema.GetProperty("properties").GetProperty("englishQuery").GetProperty("type").GetString().Should().Be("string");
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsWithHugeTopK_ReturnsEveryMatchInsteadOfWrappingAround()
    {
        // Arrange
        const string input = """{"query":"GPS","englishQuery":"GPS","docType":null,"componentId":null,"topK":1e12}""";

        // Act
        var result = await Call("search_docs", input);

        // Assert
        result.GetProperty("results").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsUnknownComponent_ReturnsEmptyResultsWithHint()
    {
        // Arrange
        const string input = """{"query":"anything","componentId":"unknown-component"}""";

        // Act
        var result = await Call("search_docs", input);

        // Assert
        result.GetProperty("results").GetArrayLength().Should().Be(0);
        result.GetProperty("hint").GetString().Should().Contain("No documents");
    }

    [Fact]
    public async Task DispatchAsync_SearchDocsWithOutOfRangeTopK_ClampsIntoSaneRange()
    {
        // Arrange
        const string zeroInput = """{"query":"x","topK":0}""";
        const string hugeInput = """{"query":"x","topK":100000}""";

        // Act
        var zero = await Call("search_docs", zeroInput);
        var huge = await Call("search_docs", hugeInput);

        // Assert
        zero.GetProperty("results").GetArrayLength().Should().Be(1);
        huge.GetProperty("results").GetArrayLength().Should().Be(3);
        AdvisorTools.MaxTopK.Should().Be(50);
    }

    [Fact]
    public async Task DispatchAsync_UnknownTool_ReturnsErrorJson()
    {
        // Arrange
        const string input = "{}";

        // Act
        var result = await Call("fly_away", input);

        // Assert
        result.GetProperty("error").GetString().Should().Contain("fly_away");
    }

    [Fact]
    public async Task DispatchAsync_InvalidEnumInInput_ReturnsErrorInsteadOfThrowing()
    {
        // Arrange
        const string input = """{"type":"Quadcopter"}""";

        // Act
        var result = await Call("find_components", input);

        // Assert
        result.GetProperty("error").GetString().Should().Contain("Quadcopter");
    }

    [Fact]
    public async Task DispatchAsync_FailingTool_LogsWarningWithTheException()
    {
        // Arrange
        var logger = new ListLogger();
        var store = new FakeDocStore { SearchFailure = new IOException("connection refused") };
        var tools = new AdvisorTools(CatalogStore.Load(CatalogStoreTests.TestCatalogDir), store, new FakeEmbeddingGenerator(), logger);
        var input = JsonDocument.Parse("""{"query":"x"}""").RootElement;

        // Act
        await tools.DispatchAsync("search_docs", input, CancellationToken.None);

        // Assert
        var warning = logger.Entries.Should().ContainSingle(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning).Subject;
        warning.Message.Should().Contain("search_docs");
        warning.Exception.Should().BeOfType<IOException>();
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(IOException))]
    public async Task DispatchAsync_UnreachableService_FlagsResultAsUnavailable(Type exceptionType)
    {
        // Arrange
        _store.SearchFailure = (Exception)Activator.CreateInstance(exceptionType, "down")!;

        // Act
        var result = await Call("search_docs", """{"query":"x"}""");

        // Assert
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
    public void IsUnavailable_HttpFailureStatus_IsUnavailableOnlyWhenTransient(int? status, bool expected)
    {
        // Arrange
        var exception = new HttpRequestException("x", null, (System.Net.HttpStatusCode?)status);

        // Act
        var result = AdvisorTools.IsUnavailable(exception);

        // Assert
        result.Should().Be(expected);
    }

    [Fact]
    public void IsUnavailable_MissingFileOrDirectoryVersusOtherIoFailure_IsUnavailableOnlyForOtherIo()
    {
        // Arrange
        var missingFile = new FileNotFoundException("x");
        var missingDirectory = new DirectoryNotFoundException("x");
        var otherIo = new IOException("x");

        // Act
        var missingFileResult = AdvisorTools.IsUnavailable(missingFile);
        var missingDirectoryResult = AdvisorTools.IsUnavailable(missingDirectory);
        var otherIoResult = AdvisorTools.IsUnavailable(otherIo);

        // Assert
        missingFileResult.Should().BeFalse();
        missingDirectoryResult.Should().BeFalse();
        otherIoResult.Should().BeTrue();
    }

    [Fact]
    public async Task DispatchAsync_InvalidEnumInInput_IsNotFlaggedAsUnavailable()
    {
        // Arrange
        const string input = """{"type":"Quadcopter"}""";

        // Act
        var result = await Call("find_components", input);

        // Assert
        result.TryGetProperty("unavailable", out _).Should().BeFalse();
    }
}
