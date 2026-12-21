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
