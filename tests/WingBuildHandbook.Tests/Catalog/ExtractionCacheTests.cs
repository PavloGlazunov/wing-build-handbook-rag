using FluentAssertions;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public sealed class ExtractionCacheTests : IDisposable
{
    private const string OneComponent = """{"components":[{"id":"","name":"Stack FC","type":"FlightController"}]}""";

    private readonly string _dir = Directory.CreateTempSubdirectory("fpv-extraction").FullName;
    private int _calls;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SpecExtractor Extractor(string completion, string identity = "Vertex|model-a")
    {
        return new SpecExtractor((_, _, _, _) =>
        {
            _calls++;
            return Task.FromResult(completion);
        }, new ExtractionCache(_dir, identity));
    }

    [Fact]
    public void Key_ModelPromptSchemaOrTextChanges_ProducesDifferentKey()
    {
        // Arrange
        var cache = new ExtractionCache(_dir, "Vertex|model-a");

        // Act
        var key = cache.Key("system", "schema", "text");

        // Assert
        key.Should().Be(new ExtractionCache(_dir, "Vertex|model-a").Key("system", "schema", "text"));
        new[]
        {
            new ExtractionCache(_dir, "Vertex|model-b").Key("system", "schema", "text"),
            cache.Key("other", "schema", "text"),
            cache.Key("system", "other", "text"),
            cache.Key("system", "schema", "other"),
        }.Should().OnlyContain(k => k != key);
    }

    [Fact]
    public async Task PutAsync_StoredAndBlankCompletions_ReadsBackStoredOneAndSkipsBlank()
    {
        // Arrange
        var cache = new ExtractionCache(_dir, "x");

        // Act
        await cache.PutAsync("k1", "{\"a\":1}", CancellationToken.None);
        await cache.PutAsync("k2", "  ", CancellationToken.None);

        // Assert
        cache.TryGet("k1").Should().Be("{\"a\":1}");
        cache.TryGet("k2").Should().BeNull();
        cache.TryGet("never").Should().BeNull();
        Directory.GetFiles(_dir).Should().ContainSingle().Which.Should().EndWith("k1.json");
    }

    [Fact]
    public async Task ExtractManyAsync_SameTextUnderDifferentFileNames_ExtractsOnce()
    {
        // Arrange
        var extractor = Extractor(OneComponent);

        // Act
        var first = await extractor.ExtractManyAsync("a.pdf", "same text", null, CancellationToken.None);
        var second = await extractor.ExtractManyAsync("renamed.pdf", "same text", null, CancellationToken.None);

        // Assert
        _calls.Should().Be(1);
        first.Single().SourceFile.Should().Be("a.pdf");
        second.Single().SourceFile.Should().Be("renamed.pdf");
    }

    [Fact]
    public async Task ExtractManyAsync_CachedDocumentWithTakenId_AssignsIdAgainOnEveryRead()
    {
        // Arrange
        var extractor = Extractor(OneComponent);

        // Act
        await extractor.ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);
        var second = await extractor.ExtractManyAsync("a.pdf", "text", ["upload-stack-fc-flightcontroller"], CancellationToken.None);

        // Assert
        _calls.Should().Be(1);
        second.Single().Id.Should().Be("upload-stack-fc-flightcontroller-2");
    }

    [Fact]
    public async Task ExtractManyAsync_CachedCompletionWithUnstatedNumber_StillRunsStatedNumbersCheck()
    {
        // Arrange
        var extractor = Extractor("""{"components":[{"id":"","name":"FC","type":"FlightController","weightGrams":99}]}""");

        // Act
        var first = await extractor.ExtractManyAsync("a.pdf", "weighs nothing stated", null, CancellationToken.None);
        var second = await extractor.ExtractManyAsync("a.pdf", "weighs nothing stated", null, CancellationToken.None);

        // Assert
        _calls.Should().Be(1);
        first.Single().WeightGrams.Should().BeNull();
        second.Single().WeightGrams.Should().BeNull();
    }

    [Fact]
    public async Task ExtractManyAsync_AnotherTextOrAnotherModel_RunsNewExtraction()
    {
        // Arrange
        var firstExtractor = Extractor(OneComponent);
        var secondExtractor = Extractor(OneComponent);
        var otherModelExtractor = Extractor(OneComponent, identity: "Vertex|model-b");

        // Act
        await firstExtractor.ExtractManyAsync("a.pdf", "text one", null, CancellationToken.None);
        await secondExtractor.ExtractManyAsync("a.pdf", "text two", null, CancellationToken.None);
        await otherModelExtractor.ExtractManyAsync("a.pdf", "text one", null, CancellationToken.None);

        // Assert
        _calls.Should().Be(3);
    }

    [Fact]
    public async Task ExtractManyAsync_CompletionThatDoesNotParse_IsNotCached()
    {
        // Arrange
        var bad = Extractor("""{"nothing":true}""");

        // Act
        var act = () => bad.ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidDataException>();

        Directory.Exists(_dir).Should().BeTrue();
        Directory.GetFiles(_dir).Should().BeEmpty();
        await Extractor(OneComponent).ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);
        _calls.Should().Be(2);
    }

    [Fact]
    public async Task ExtractManyAsync_CachedEntryThatNoLongerParses_ReplacesItWithFreshCall()
    {
        // Arrange
        var cache = new ExtractionCache(_dir, "Vertex|model-a");
        await cache.PutAsync(cache.Key(SpecExtractor.ManySystemPrompt, ComponentSchema.ListJson, "text"), """{"old":"shape"}""", CancellationToken.None);
        var extractor = Extractor(OneComponent);

        // Act
        var components = await extractor.ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);
        await extractor.ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);

        // Assert
        components.Should().ContainSingle();
        _calls.Should().Be(1);
    }

    private const string OnePad = """{"pads":[{"label":"TX1","function":"UartTx","group":"UART1","voltageV":null,"note":""}]}""";

    private PinoutExtractor PinoutWith(string completion, string identity = "Vertex|model-a")
    {
        return new PinoutExtractor((_, _, _) =>
        {
            _calls++;
            return Task.FromResult(completion);
        }, new ExtractionCache(_dir, identity));
    }

    [Fact]
    public async Task ExtractAsync_SameComponentAndText_ExtractsOnceAndReturnsSamePinout()
    {
        // Arrange
        var extractor = PinoutWith(OnePad);

        // Act
        var first = await extractor.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None);
        var second = await extractor.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None);

        // Assert
        _calls.Should().Be(1);
        second.Should().BeEquivalentTo(first);
        second.Verified.Should().BeFalse();
    }

    [Fact]
    public async Task ExtractAsync_AnotherTextIdNameOrModel_RunsNewExtraction()
    {
        // Arrange
        var extractor = PinoutWith(OnePad);
        var otherModel = PinoutWith(OnePad, identity: "Vertex|model-b");

        // Act
        await extractor.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None);
        await extractor.ExtractAsync("gps-a", "GPS A", "changed text", CancellationToken.None);
        await extractor.ExtractAsync("gps-b", "GPS A", "page text", CancellationToken.None);
        await extractor.ExtractAsync("gps-a", "Renamed", "page text", CancellationToken.None);
        await otherModel.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None);

        // Assert
        _calls.Should().Be(5);
    }

    [Fact]
    public async Task ExtractAsync_CachedCompletionWithDuplicatePads_StillDropsThemOnRead()
    {
        // Arrange
        var extractor = PinoutWith("""
            {"pads":[
              {"label":" G ","function":"Ground","group":"","voltageV":null,"note":""},
              {"label":"g","function":"Ground","group":"","voltageV":null,"note":""}]}
            """);

        // Act
        await extractor.ExtractAsync("x", "X", "t", CancellationToken.None);
        var second = await extractor.ExtractAsync("x", "X", "t", CancellationToken.None);

        // Assert
        _calls.Should().Be(1);
        second.Pads.Should().ContainSingle().Which.Label.Should().Be("G");
    }

    [Fact]
    public async Task ExtractAsync_CompletionThatDoesNotParse_IsNotCached()
    {
        // Arrange
        var bad = PinoutWith("""{"pads":"none"}""");

        // Act
        var act = () => bad.ExtractAsync("comp-1", "Comp", "t", CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<InvalidDataException>()).WithMessage("*comp-1*");
        Directory.GetFiles(_dir).Should().BeEmpty();
        await PinoutWith(OnePad).ExtractAsync("comp-1", "Comp", "t", CancellationToken.None);
        _calls.Should().Be(2);
    }

    [Theory]
    [InlineData("""{"pads":[]}""")]
    [InlineData("""{"pads":null}""")]
    [InlineData("""{}""")]
    [InlineData("""{"pads":[{"label":"  ","function":"Other","group":"","voltageV":null,"note":""}]}""")]
    public async Task ExtractAsync_CompletionWithNoUsablePads_IsRejectedAndNotCached(string completion)
    {
        // Arrange
        var extractor = PinoutWith(completion);

        // Act
        var act = () => extractor.ExtractAsync("comp-1", "Comp", "t", CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<InvalidDataException>()).WithMessage("*comp-1*");
        Directory.GetFiles(_dir).Should().BeEmpty();
    }

    [Fact]
    public async Task ExtractAsync_RefreshOverCachedAnswer_AsksModelAgainAndReplacesEntry()
    {
        // Arrange
        string[] answers = [OnePad, OnePad.Replace("TX1", "TX2")];
        var extractor = new PinoutExtractor((_, _, _) => Task.FromResult(answers[_calls++]), new ExtractionCache(_dir, "Vertex|model-a"));
        await extractor.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None);

        // Act
        var refreshed = await extractor.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None, refresh: true);
        var afterwards = await extractor.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None);

        // Assert
        _calls.Should().Be(2);
        refreshed.Pads.Should().ContainSingle().Which.Label.Should().Be("TX2");
        afterwards.Should().BeEquivalentTo(refreshed);
    }

    [Fact]
    public async Task ExtractAsync_RefreshAnswerThatDoesNotParse_KeepsPreviousEntry()
    {
        // Arrange
        string[] answers = [OnePad, """{"pads":[]}"""];
        var extractor = new PinoutExtractor((_, _, _) => Task.FromResult(answers[_calls++]), new ExtractionCache(_dir, "Vertex|model-a"));
        var first = await extractor.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None);

        // Act
        var act = () => extractor.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None, refresh: true);

        // Assert
        await act.Should().ThrowAsync<InvalidDataException>();
        (await extractor.ExtractAsync("gps-a", "GPS A", "page text", CancellationToken.None)).Should().BeEquivalentTo(first);
        _calls.Should().Be(2);
    }

    [Fact]
    public async Task ExtractAsync_SpecAndPinoutOverSameText_DoNotShareEntries()
    {
        // Arrange
        var pinout = PinoutWith(OnePad);
        var spec = Extractor("""{"id":"x","name":"GPS","type":"Gps"}""");

        // Act
        await spec.ExtractJsonAsync("gps-a", "same", CancellationToken.None);
        await pinout.ExtractAsync("gps-a", "GPS A", "same", CancellationToken.None);

        // Assert
        _calls.Should().Be(2);
        Directory.GetFiles(_dir).Should().HaveCount(2);
    }

    [Fact]
    public async Task ExtractJsonAsync_RepeatedComponentIdAndText_IsCachedPerComponentIdAndText()
    {
        // Arrange
        var extractor = Extractor("""{"id":"x","name":"GPS","type":"Gps"}""");

        // Act
        await extractor.ExtractJsonAsync("gps-a", "body", CancellationToken.None);
        await extractor.ExtractJsonAsync("gps-a", "body", CancellationToken.None);
        var other = await extractor.ExtractJsonAsync("gps-b", "body", CancellationToken.None);

        // Assert
        _calls.Should().Be(2);
        CatalogJson.Deserialize(other).Id.Should().Be("gps-b");
    }
}
