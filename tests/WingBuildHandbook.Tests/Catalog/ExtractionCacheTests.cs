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
    public void The_key_follows_model_prompt_schema_and_text()
    {
        var cache = new ExtractionCache(_dir, "Vertex|model-a");
        var key = cache.Key("system", "schema", "text");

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
    public async Task A_stored_completion_is_read_back_and_a_blank_one_is_not_stored()
    {
        var cache = new ExtractionCache(_dir, "x");

        await cache.PutAsync("k1", "{\"a\":1}", CancellationToken.None);
        await cache.PutAsync("k2", "  ", CancellationToken.None);

        cache.TryGet("k1").Should().Be("{\"a\":1}");
        cache.TryGet("k2").Should().BeNull();
        cache.TryGet("never").Should().BeNull();
        Directory.GetFiles(_dir).Should().ContainSingle().Which.Should().EndWith("k1.json");
    }

    [Fact]
    public async Task The_same_text_is_extracted_once_whatever_the_file_is_called()
    {
        var extractor = Extractor(OneComponent);

        var first = await extractor.ExtractManyAsync("a.pdf", "same text", null, CancellationToken.None);
        var second = await extractor.ExtractManyAsync("renamed.pdf", "same text", null, CancellationToken.None);

        _calls.Should().Be(1);
        first.Single().SourceFile.Should().Be("a.pdf");
        second.Single().SourceFile.Should().Be("renamed.pdf");
    }

    [Fact]
    public async Task Ids_are_assigned_on_every_read_so_a_cached_document_still_avoids_taken_ids()
    {
        var extractor = Extractor(OneComponent);

        await extractor.ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);
        var second = await extractor.ExtractManyAsync("a.pdf", "text", ["upload-stack-fc-flightcontroller"], CancellationToken.None);

        _calls.Should().Be(1);
        second.Single().Id.Should().Be("upload-stack-fc-flightcontroller-2");
    }

    [Fact]
    public async Task The_stated_numbers_check_still_runs_on_a_cached_completion()
    {
        var extractor = Extractor("""{"components":[{"id":"","name":"FC","type":"FlightController","weightGrams":99}]}""");

        var first = await extractor.ExtractManyAsync("a.pdf", "weighs nothing stated", null, CancellationToken.None);
        var second = await extractor.ExtractManyAsync("a.pdf", "weighs nothing stated", null, CancellationToken.None);

        _calls.Should().Be(1);
        first.Single().WeightGrams.Should().BeNull();
        second.Single().WeightGrams.Should().BeNull();
    }

    [Fact]
    public async Task Another_text_or_another_model_is_a_new_extraction()
    {
        await Extractor(OneComponent).ExtractManyAsync("a.pdf", "text one", null, CancellationToken.None);
        await Extractor(OneComponent).ExtractManyAsync("a.pdf", "text two", null, CancellationToken.None);
        await Extractor(OneComponent, identity: "Vertex|model-b").ExtractManyAsync("a.pdf", "text one", null, CancellationToken.None);

        _calls.Should().Be(3);
    }

    [Fact]
    public async Task A_completion_that_does_not_parse_is_not_cached()
    {
        var bad = Extractor("""{"nothing":true}""");

        var act = () => bad.ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);
        await act.Should().ThrowAsync<InvalidDataException>();

        Directory.Exists(_dir).Should().BeTrue();
        Directory.GetFiles(_dir).Should().BeEmpty();
        await Extractor(OneComponent).ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);
        _calls.Should().Be(2);
    }

    [Fact]
    public async Task A_cached_entry_that_no_longer_parses_is_replaced_by_a_fresh_call()
    {
        var cache = new ExtractionCache(_dir, "Vertex|model-a");
        await cache.PutAsync(cache.Key(SpecExtractor.ManySystemPrompt, ComponentSchema.ListJson, "text"), """{"old":"shape"}""", CancellationToken.None);
        var extractor = Extractor(OneComponent);

        var components = await extractor.ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);
        await extractor.ExtractManyAsync("a.pdf", "text", null, CancellationToken.None);

        components.Should().ContainSingle();
        _calls.Should().Be(1);
    }

    [Fact]
    public async Task Single_component_extraction_is_cached_per_component_id_and_text()
    {
        var extractor = Extractor("""{"id":"x","name":"GPS","type":"Gps"}""");

        await extractor.ExtractJsonAsync("gps-a", "body", CancellationToken.None);
        await extractor.ExtractJsonAsync("gps-a", "body", CancellationToken.None);
        var other = await extractor.ExtractJsonAsync("gps-b", "body", CancellationToken.None);

        _calls.Should().Be(2);
        CatalogJson.Deserialize(other).Id.Should().Be("gps-b");
    }
}
