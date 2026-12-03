using System.Text.Json;
using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class PinoutModelTests
{
    private const string WithPinout = """
        {
          "id": "fc", "name": "FC", "type": "FlightController",
          "pinout": {
            "verified": true,
            "pads": [
              { "label": "Tx5", "function": "UartTx", "group": "UART5", "voltageV": null, "note": "" },
              { "label": "4V5", "function": "Power", "group": "", "voltageV": 4.5, "note": "also powered from USB" }
            ]
          }
        }
        """;

    [Fact]
    public void Pinout_is_read_from_catalog_json()
    {
        var component = CatalogJson.Deserialize(WithPinout);

        component.Pinout.Should().NotBeNull();
        component.Pinout!.Verified.Should().BeTrue();
        component.Pinout.Pads.Should().HaveCount(2);
        component.Pinout.Pads[0].Should().Be(new PinoutPad("Tx5", PinFunction.UartTx, "UART5", null, ""));
        component.Pinout.Pads[1].VoltageV.Should().Be(4.5);
        component.Pinout.Pads[1].Note.Should().Be("also powered from USB");
    }

    [Fact]
    public void Missing_pinout_is_null_not_empty() =>
        CatalogJson.Deserialize("""{ "id": "x", "name": "X", "type": "Gps" }""").Pinout.Should().BeNull();

    [Fact]
    public void Omitted_group_note_and_voltage_default_to_empty_and_null()
    {
        var component = CatalogJson.Deserialize("""
            { "id": "x", "name": "X", "type": "Gps", "pinout": { "verified": false, "pads": [ { "label": "G", "function": "Ground" } ] } }
            """);

        component.Pinout!.Pads.Single().Should().Be(new PinoutPad("G", PinFunction.Ground, "", null, ""));
    }

    [Fact]
    public void Pinout_survives_a_serialize_deserialize_round_trip()
    {
        var original = CatalogJson.Deserialize(WithPinout);

        var copy = CatalogJson.Deserialize(CatalogJson.Serialize(original));

        copy.Pinout!.Verified.Should().BeTrue();
        copy.Pinout.Pads.Should().Equal(original.Pinout!.Pads);
    }

    [Fact]
    public void Pin_functions_are_written_as_names()
    {
        CatalogJson.Serialize(CatalogJson.Deserialize(WithPinout)).Should().Contain("\"function\": \"UartTx\"");
    }

    [Fact]
    public void Unknown_pin_function_is_rejected()
    {
        var act = () => CatalogJson.Deserialize("""
            { "id": "x", "name": "X", "type": "Gps", "pinout": { "verified": false, "pads": [ { "label": "A", "function": "Laser" } ] } }
            """);

        act.Should().Throw<JsonException>();
    }
}
