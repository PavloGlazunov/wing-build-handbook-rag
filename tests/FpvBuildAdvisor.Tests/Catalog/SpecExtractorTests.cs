using FluentAssertions;
using FpvBuildAdvisor.Core.Catalog;

namespace FpvBuildAdvisor.Tests.Catalog;

public class SpecExtractorTests
{
    private sealed record Call(string SystemPrompt, string UserText, string SchemaJson);

    private static (SpecExtractor Extractor, List<Call> Calls) Create(string completion)
    {
        var calls = new List<Call>();
        var extractor = new SpecExtractor((system, user, schema, _) =>
        {
            calls.Add(new Call(system, user, schema));
            return Task.FromResult(completion);
        });
        return (extractor, calls);
    }

    [Fact]
    public async Task Extractor_returns_valid_catalog_json_and_forces_id()
    {
        var (extractor, _) = Create("""{ "id": "wrong", "name": "Matek F405-WTE", "type": "FlightController", "uartCount": 6 }""");

        var json = await extractor.ExtractJsonAsync("matek-f405-wte", "datasheet text", CancellationToken.None);

        var component = CatalogJson.Deserialize(json);
        component.Id.Should().Be("matek-f405-wte");
        component.Name.Should().Be("Matek F405-WTE");
        component.UartCount.Should().Be(6);
        json.Should().Contain("\"weightGrams\": null"); // normalized through Component → all fields present
    }

    [Fact]
    public async Task Extractor_passes_schema_component_id_and_text_to_completer()
    {
        var (extractor, calls) = Create("""{ "id": "gps", "name": "GPS", "type": "Gps" }""");

        await extractor.ExtractJsonAsync("gps", "the datasheet body", CancellationToken.None);

        var call = calls.Should().ContainSingle().Subject;
        call.SchemaJson.Should().Be(ComponentSchema.Json);
        call.UserText.Should().StartWith("Component id: gps").And.Contain("the datasheet body");
        call.SystemPrompt.Should().Contain("null").And.Contain("Never guess");
    }

    [Fact]
    public async Task Extractor_throws_invalid_data_when_completion_is_not_a_component()
    {
        var (extractor, _) = Create("""{ "id": "x", "name": "X", "type": "Spaceship" }""");

        var act = () => extractor.ExtractJsonAsync("x", "text", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidDataException>();
    }
}
