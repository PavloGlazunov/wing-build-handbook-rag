using System.Text.Json.Nodes;
using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class ExtractionCheckTests
{
    private static JsonObject Item(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void A_value_the_text_never_states_is_cleared_and_stated_ones_are_kept()
    {
        var item = Item("""{"weightGrams":7.5,"inputVoltageMinV":7,"inputVoltageMaxV":27,"currentDrawA":null,"maxCurrentA":60}""");

        var dropped = ExtractionCheck.DropUnstated(item, "Weight 7,5 g. Input 7-12V.\n--- page 27 ---\nESC 35A");

        dropped.Should().Equal("inputVoltageMaxV", "maxCurrentA");
        item["weightGrams"]!.GetValue<double>().Should().Be(7.5, "a decimal comma in the document is read as a decimal point");
        item["inputVoltageMinV"]!.GetValue<double>().Should().Be(7);
        item["inputVoltageMaxV"].Should().BeNull("27 occurs only in a page marker");
        item["maxCurrentA"].Should().BeNull();
    }

    [Fact]
    public void A_bec_rail_is_removed_unless_both_its_numbers_are_stated()
    {
        var item = Item("""{"becOutputs":[{"voltage":5,"maxCurrentA":2},{"voltage":9,"maxCurrentA":2}]}""");

        var dropped = ExtractionCheck.DropUnstated(item, "5V BEC 2A");

        dropped.Should().Equal("becOutputs");
        item["becOutputs"]!.AsArray().Should().ContainSingle().Which!["voltage"]!.GetValue<double>().Should().Be(5);
    }

    [Fact]
    public async Task Extract_many_applies_the_check_so_a_made_up_rating_becomes_unknown()
    {
        var extractor = new SpecExtractor((_, _, _, _) => Task.FromResult(
            """{"components":[{"id":"","name":"Stack ESC","type":"Esc","maxCurrentA":60,"servoOutputs":4}]}"""));

        var components = await extractor.ExtractManyAsync("stack.pdf", "ESC rated 35A continuous", null, CancellationToken.None);

        components.Single().MaxCurrentA.Should().BeNull();
        components.Single().ServoOutputs.Should().Be(4, "counts are not checked against the text");
    }
}
