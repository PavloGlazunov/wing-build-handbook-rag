using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class PinoutExtractorTests
{
    private static PinoutExtractor Extractor(string response, List<(string System, string User)>? calls = null) =>
        new((system, user, _) =>
        {
            calls?.Add((system, user));
            return Task.FromResult(response);
        });

    private const string OnePadJson = """{ "pads": [ { "label": "TX1", "function": "UartTx", "group": "UART1", "voltageV": null, "note": "" } ] }""";

    [Fact]
    public async Task ExtractAsync_WithoutCache_EveryCallGoesToModel()
    {
        // Arrange
        var calls = new List<(string System, string User)>();
        var extractor = Extractor(OnePadJson, calls);

        // Act
        await extractor.ExtractAsync("gps-a", "GPS A", "t", CancellationToken.None);
        await extractor.ExtractAsync("gps-a", "GPS A", "t", CancellationToken.None, refresh: true);
        await extractor.ExtractAsync("gps-a", "GPS A", "t", CancellationToken.None);

        // Assert
        calls.Should().HaveCount(3);
    }

    [Fact]
    public async Task ExtractAsync_ValidPadsResponse_ReturnsUnverifiedPinout()
    {
        // Arrange
        var extractor = Extractor("""
            { "pads": [
              { "label": "Tx5", "function": "UartTx", "group": "UART5", "voltageV": null, "note": "" },
              { "label": "4V5", "function": "Power", "group": "", "voltageV": 4.5, "note": "also from USB" }
            ] }
            """);

        // Act
        var pinout = await extractor.ExtractAsync("matek-f405-wte", "Matek F405-WTE", "page text", CancellationToken.None);

        // Assert
        pinout.Verified.Should().BeFalse("only a person can verify pads against the datasheet");
        pinout.Pads.Should().Equal(
            new PinoutPad("Tx5", PinFunction.UartTx, "UART5", null, ""),
            new PinoutPad("4V5", PinFunction.Power, "", 4.5, "also from USB"));
    }

    [Fact]
    public async Task ExtractAsync_AnyComponent_RequestNamesComponentAndCarriesTextAndNoGuessingRule()
    {
        // Arrange
        var calls = new List<(string System, string User)>();
        var extractor = Extractor(OnePadJson, calls);

        // Act
        await extractor.ExtractAsync("rush-max-solo", "Rush Max Solo", "HARNESS TEXT", CancellationToken.None);

        // Assert
        calls.Should().ContainSingle();
        calls[0].User.Should().Contain("rush-max-solo").And.Contain("Rush Max Solo").And.Contain("HARNESS TEXT");
        calls[0].System.Should().Contain("Never guess").And.Contain("only the pads of this component");
    }

    [Fact]
    public async Task ExtractAsync_PadsWithoutLabelAndExactDuplicates_DropsThem()
    {
        // Arrange
        var extractor = Extractor("""
            { "pads": [
              { "label": "  ", "function": "Other", "group": "", "voltageV": null, "note": "" },
              { "label": "G", "function": "Ground", "group": "", "voltageV": null, "note": "" },
              { "label": "g", "function": "Ground", "group": "", "voltageV": null, "note": "second ground pad" },
              { "label": "G", "function": "Other", "group": "", "voltageV": null, "note": "" }
            ] }
            """);

        // Act
        var pinout = await extractor.ExtractAsync("x", "X", "t", CancellationToken.None);

        // Assert
        pinout.Pads.Select(p => (p.Label, p.Function)).Should().Equal(("G", PinFunction.Ground), ("G", PinFunction.Other));
    }

    [Fact]
    public async Task ExtractAsync_LabelWithSurroundingSpaces_TrimsLabel()
    {
        // Arrange
        var extractor = Extractor("""{ "pads": [ { "label": " TX1 ", "function": "UartTx", "group": "UART1", "voltageV": null, "note": "" } ] }""");

        // Act
        var pinout = await extractor.ExtractAsync("x", "X", "t", CancellationToken.None);

        // Assert
        pinout.Pads.Single().Label.Should().Be("TX1");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "pads": "none" }""")]
    [InlineData("""{ "pads": [ { "label": "A", "function": "Laser", "group": "", "voltageV": null, "note": "" } ] }""")]
    public async Task ExtractAsync_MalformedResponse_ThrowsInvalidDataExceptionWithComponentId(string response)
    {
        // Arrange
        var extractor = Extractor(response);

        // Act
        var act = () => extractor.ExtractAsync("comp-1", "Comp", "t", CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<InvalidDataException>()).WithMessage("*comp-1*");
    }

    [Fact]
    public void Json_PinoutSchema_ListsPadPropertiesAndEveryPinFunction()
    {
        // Arrange
        var schema = JsonDocument.Parse(PinoutSchema.Json).RootElement;

        // Act
        var pad = schema.GetProperty("properties").GetProperty("pads").GetProperty("items");

        // Assert
        pad.GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("label", "function", "group", "voltageV", "note");
        pad.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo("label", "function", "group", "voltageV", "note");
        pad.GetProperty("properties").GetProperty("function").GetProperty("enum").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo(Enum.GetNames<PinFunction>());
    }

    [Fact]
    public void Json_PinoutSchemaProperties_AreSubsetOfPadModel()
    {
        // Arrange
        var modelProperties = typeof(PinoutPad).GetProperties().Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]);

        // Act
        var pad = JsonDocument.Parse(PinoutSchema.Json).RootElement.GetProperty("properties").GetProperty("pads").GetProperty("items");

        // Assert
        pad.GetProperty("properties").EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(modelProperties);
    }

    [Fact]
    public void Json_PinoutSchema_StaysUnderApiLimitOf16UnionTypedParameters()
    {
        // Arrange
        var schema = JsonDocument.Parse(PinoutSchema.Json).RootElement;

        // Act
        var anyOfCount = CountAnyOf(schema);

        // Assert
        anyOfCount.Should().BeLessThanOrEqualTo(16);
    }

    private static int CountAnyOf(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Sum(p => (p.NameEquals("anyOf") ? 1 : 0) + CountAnyOf(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Sum(CountAnyOf),
        _ => 0,
    };
}
