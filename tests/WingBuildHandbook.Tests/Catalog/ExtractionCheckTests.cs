using System.Text.Json.Nodes;
using FluentAssertions;
using WingBuildHandbook.Core.Extraction;

namespace WingBuildHandbook.Tests.Catalog;

public class ExtractionCheckTests
{
    private static JsonObject Item(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void DropUnstated_ValueTextNeverStates_ClearsItAndKeepsStatedOnes()
    {
        // Arrange
        var item = Item("""{"weightGrams":7.5,"inputVoltageMinV":7,"inputVoltageMaxV":27,"currentDrawA":null,"maxCurrentA":60}""");

        // Act
        var dropped = ExtractionCheck.DropUnstated(item, "Weight 7,5 g. Input 7-12V.\n--- page 27 ---\nESC 35A");

        // Assert
        dropped.Should().Equal("inputVoltageMaxV", "maxCurrentA");
        item["weightGrams"]!.GetValue<double>().Should().Be(7.5, "a decimal comma in the document is read as a decimal point");
        item["inputVoltageMinV"]!.GetValue<double>().Should().Be(7);
        item["inputVoltageMaxV"].Should().BeNull("27 occurs only in a page marker");
        item["maxCurrentA"].Should().BeNull();
    }

    [Fact]
    public void DropUnstated_BecRailWithOneUnstatedNumber_RemovesTheRail()
    {
        // Arrange
        var item = Item("""{"becOutputs":[{"voltage":5,"maxCurrentA":2},{"voltage":9,"maxCurrentA":2}]}""");

        // Act
        var dropped = ExtractionCheck.DropUnstated(item, "5V BEC 2A");

        // Assert
        dropped.Should().Equal("becOutputs");
        item["becOutputs"]!.AsArray().Should().ContainSingle().Which!["voltage"]!.GetValue<double>().Should().Be(5);
    }

    [Fact]
    public async Task ExtractManyAsync_MadeUpRating_BecomesUnknown()
    {
        // Arrange
        var extractor = new SpecExtractor((_, _, _, _) => Task.FromResult(
            """{"components":[{"id":"","name":"Stack ESC","type":"Esc","maxCurrentA":60,"servoOutputs":4}]}"""));

        // Act
        var components = await extractor.ExtractManyAsync("stack.pdf", "ESC rated 35A continuous", null, CancellationToken.None);

        // Assert
        components.Single().MaxCurrentA.Should().BeNull();
        components.Single().ServoOutputs.Should().Be(4, "counts are not checked against the text");
    }
}
