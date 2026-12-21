using System.Text.Json;
using FluentAssertions;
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
    public void Deserialize_JsonWithPinout_ReadsPinoutFromCatalogJson()
    {
        // Arrange
        var json = WithPinout;

        // Act
        var component = CatalogJson.Deserialize(json);

        // Assert
        component.Pinout.Should().NotBeNull();
        component.Pinout!.Verified.Should().BeTrue();
        component.Pinout.Pads.Should().HaveCount(2);
        component.Pinout.Pads[0].Should().Be(new PinoutPad("Tx5", PinFunction.UartTx, "UART5", null, ""));
        component.Pinout.Pads[1].VoltageV.Should().Be(4.5);
        component.Pinout.Pads[1].Note.Should().Be("also powered from USB");
    }

    [Fact]
    public void Deserialize_JsonWithoutPinout_ReturnsNullPinoutNotEmpty()
    {
        // Arrange
        var json = """{ "id": "x", "name": "X", "type": "Gps" }""";

        // Act
        var component = CatalogJson.Deserialize(json);

        // Assert
        component.Pinout.Should().BeNull();
    }

    [Fact]
    public void Deserialize_PadWithOmittedGroupNoteAndVoltage_DefaultsToEmptyAndNull()
    {
        // Arrange
        var json = """
            { "id": "x", "name": "X", "type": "Gps", "pinout": { "verified": false, "pads": [ { "label": "G", "function": "Ground" } ] } }
            """;

        // Act
        var component = CatalogJson.Deserialize(json);

        // Assert
        component.Pinout!.Pads.Single().Should().Be(new PinoutPad("G", PinFunction.Ground, "", null, ""));
    }

    [Fact]
    public void Serialize_ComponentWithPinout_SurvivesRoundTrip()
    {
        // Arrange
        var original = CatalogJson.Deserialize(WithPinout);

        // Act
        var copy = CatalogJson.Deserialize(CatalogJson.Serialize(original));

        // Assert
        copy.Pinout!.Verified.Should().BeTrue();
        copy.Pinout.Pads.Should().Equal(original.Pinout!.Pads);
    }

    [Fact]
    public void Serialize_ComponentWithPinout_WritesPinFunctionsAsNames()
    {
        // Arrange
        var component = CatalogJson.Deserialize(WithPinout);

        // Act
        var json = CatalogJson.Serialize(component);

        // Assert
        json.Should().Contain("\"function\": \"UartTx\"");
    }

    [Fact]
    public void Deserialize_UnknownPinFunction_ThrowsJsonException()
    {
        // Arrange
        var json = """
            { "id": "x", "name": "X", "type": "Gps", "pinout": { "verified": false, "pads": [ { "label": "A", "function": "Laser" } ] } }
            """;

        // Act
        var act = () => CatalogJson.Deserialize(json);

        // Assert
        act.Should().Throw<JsonException>();
    }
}
