using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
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

    [Fact]
    public async Task Pads_are_parsed_into_an_unverified_pinout()
    {
        var pinout = await Extractor("""
            { "pads": [
              { "label": "Tx5", "function": "UartTx", "group": "UART5", "voltageV": null, "note": "" },
              { "label": "4V5", "function": "Power", "group": "", "voltageV": 4.5, "note": "also from USB" }
            ] }
            """).ExtractAsync("matek-f405-wte", "Matek F405-WTE", "page text", CancellationToken.None);

        pinout.Verified.Should().BeFalse("only a person can verify pads against the datasheet");
        pinout.Pads.Should().Equal(
            new PinoutPad("Tx5", PinFunction.UartTx, "UART5", null, ""),
            new PinoutPad("4V5", PinFunction.Power, "", 4.5, "also from USB"));
    }

    [Fact]
    public async Task Request_names_the_component_and_carries_the_text_and_a_no_guessing_rule()
    {
        var calls = new List<(string System, string User)>();

        await Extractor("""{ "pads": [] }""", calls).ExtractAsync("rush-max-solo", "Rush Max Solo", "HARNESS TEXT", CancellationToken.None);

        calls.Should().ContainSingle();
        calls[0].User.Should().Contain("rush-max-solo").And.Contain("Rush Max Solo").And.Contain("HARNESS TEXT");
        calls[0].System.Should().Contain("Never guess").And.Contain("only the pads of this component");
    }

    [Fact]
    public async Task Pads_without_a_label_and_exact_duplicates_are_dropped()
    {
        var pinout = await Extractor("""
            { "pads": [
              { "label": "  ", "function": "Other", "group": "", "voltageV": null, "note": "" },
              { "label": "G", "function": "Ground", "group": "", "voltageV": null, "note": "" },
              { "label": "g", "function": "Ground", "group": "", "voltageV": null, "note": "second ground pad" },
              { "label": "G", "function": "Other", "group": "", "voltageV": null, "note": "" }
            ] }
            """).ExtractAsync("x", "X", "t", CancellationToken.None);

        pinout.Pads.Select(p => (p.Label, p.Function)).Should().Equal(("G", PinFunction.Ground), ("G", PinFunction.Other));
    }

    [Fact]
    public async Task Labels_are_trimmed()
    {
        var pinout = await Extractor("""{ "pads": [ { "label": " TX1 ", "function": "UartTx", "group": "UART1", "voltageV": null, "note": "" } ] }""")
            .ExtractAsync("x", "X", "t", CancellationToken.None);

        pinout.Pads.Single().Label.Should().Be("TX1");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "pads": "none" }""")]
    [InlineData("""{ "pads": [ { "label": "A", "function": "Laser", "group": "", "voltageV": null, "note": "" } ] }""")]
    public async Task Malformed_responses_are_rejected_with_the_component_id(string response)
    {
        var act = () => Extractor(response).ExtractAsync("comp-1", "Comp", "t", CancellationToken.None);

        (await act.Should().ThrowAsync<InvalidDataException>()).WithMessage("*comp-1*");
    }

    [Fact]
    public void Schema_lists_the_pad_properties_and_every_pin_function()
    {
        var schema = JsonDocument.Parse(PinoutSchema.Json).RootElement;
        var pad = schema.GetProperty("properties").GetProperty("pads").GetProperty("items");

        pad.GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("label", "function", "group", "voltageV", "note");
        pad.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo("label", "function", "group", "voltageV", "note");
        pad.GetProperty("properties").GetProperty("function").GetProperty("enum").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo(Enum.GetNames<PinFunction>());
    }

    [Fact]
    public void Schema_properties_are_a_subset_of_the_pad_model()
    {
        var modelProperties = typeof(PinoutPad).GetProperties().Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]);
        var pad = JsonDocument.Parse(PinoutSchema.Json).RootElement.GetProperty("properties").GetProperty("pads").GetProperty("items");

        pad.GetProperty("properties").EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(modelProperties);
    }

    [Fact]
    public void Schema_stays_under_the_api_limit_of_16_union_typed_parameters()
    {
        CountAnyOf(JsonDocument.Parse(PinoutSchema.Json).RootElement).Should().BeLessThanOrEqualTo(16);
    }

    private static int CountAnyOf(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Sum(p => (p.NameEquals("anyOf") ? 1 : 0) + CountAnyOf(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Sum(CountAnyOf),
        _ => 0,
    };
}
