using FluentAssertions;
using WingBuildHandbook.Domain.Wiring;

namespace WingBuildHandbook.Tests.Wiring;

public class WiringPlanRendererTests
{
    private static WiringPlan Plan(
        WireConnection[]? connections = null, string[]? warnings = null, UnassignedPeripheral[]? unassigned = null, string? fc = "F405") =>
        new(connections ?? [], warnings ?? [], unassigned ?? [], fc);

    private static readonly WireConnection GpsTx = new("GPS", "TX", "Rx5", "UART5 data", "crossed: device TX to controller RX");
    private static readonly WireConnection GpsPower = new("GPS", "5V", "5V", "5 V power");
    private static readonly WireConnection GpsGround = new("GPS", "G", "G", "Ground");
    private static readonly WireConnection VtxPower = new("VTX", "DC-IN", "Battery / PDB", "Battery voltage", "accepts 4–6S");

    [Fact]
    public void ToMarkdown_TwoConnections_BuildsTableWithRowPerConnection()
    {
        // Arrange
        var plan = Plan([GpsTx, GpsPower]);

        // Act
        var markdown = plan.ToMarkdown();

        // Assert
        markdown.Should().Contain("| Device | Device pin | Target | Signal | Note |");
        markdown.Should().Contain("| GPS | TX | Rx5 | UART5 data | crossed: device TX to controller RX |");
        markdown.Should().Contain("| GPS | 5V | 5V | 5 V power |  |");
    }

    [Fact]
    public void ToMarkdown_PipeInCell_EscapesPipe()
    {
        // Arrange
        var plan = Plan([new WireConnection("A|B", "TX", "Rx1", "UART1 data", "x|y")]);

        // Act
        var markdown = plan.ToMarkdown();

        // Assert
        markdown.Should().Contain("| A\\|B | TX | Rx1 | UART1 data | x\\|y |");
    }

    [Fact]
    public void ToMarkdown_UnassignedPartsAndWarnings_ListsBoth()
    {
        // Arrange
        var plan = Plan([GpsTx], ["Pinouts not verified against the datasheets: GPS."],
            [new UnassignedPeripheral("VTX", "no free UART on F405")]);

        // Act
        var markdown = plan.ToMarkdown();

        // Assert
        markdown.Should().Contain("Not wired").And.Contain("VTX: no free UART on F405");
        markdown.Should().Contain("Warnings").And.Contain("Pinouts not verified against the datasheets: GPS.");
    }

    [Fact]
    public void ToMarkdown_NoConnections_SaysSoInsteadOfEmptyTable()
    {
        // Arrange
        var plan = Plan(warnings: ["No flight controller in the parts list"]);

        // Act
        var markdown = plan.ToMarkdown();

        // Assert
        markdown.Should().Contain("No connections planned").And.NotContain("| Device |");
        markdown.Should().Contain("No flight controller in the parts list");
    }

    [Fact]
    public void ToMarkdown_NoWarningsOrUnassigned_OmitsEmptySections()
    {
        // Arrange
        var plan = Plan([GpsTx]);

        // Act
        var markdown = plan.ToMarkdown();

        // Assert
        markdown.Should().NotContain("Warnings").And.NotContain("Not wired");
    }

    [Fact]
    public void ToMermaid_TwoConnections_DrawsFlightControllerAndEdgePerSignalConnection()
    {
        // Arrange
        var plan = Plan([GpsTx, GpsPower]);

        // Act
        var mermaid = plan.ToMermaid();

        // Assert
        mermaid.Should().StartWith("flowchart LR");
        mermaid.Should().Contain("fc[\"F405\"]");
        mermaid.Should().Contain("d0[\"GPS\"]");
        mermaid.Should().Contain("d0 -- \"TX → Rx5 (UART5 data)\" --> fc");
        mermaid.Should().Contain("d0 -- \"5V → 5V (5 V power)\" --> fc");
    }

    [Fact]
    public void ToMermaid_GroundConnection_LeavesGroundOutOfDiagram()
    {
        // Arrange
        var plan = Plan([GpsTx, GpsGround]);

        // Act
        var mermaid = plan.ToMermaid();

        // Assert
        mermaid.Should().NotContain("Ground");
    }

    [Fact]
    public void ToMermaid_WithAndWithoutBatteryConnection_AddsBatteryNodeOnlyWhenConnected()
    {
        // Arrange
        var planWithoutBattery = Plan([GpsTx]);
        var planWithBattery = Plan([GpsTx, VtxPower]);

        // Act
        var withoutBattery = planWithoutBattery.ToMermaid();
        var withBattery = planWithBattery.ToMermaid();

        // Assert
        withoutBattery.Should().NotContain("battery");

        withBattery.Should().Contain("battery[\"Battery / PDB\"]");
        withBattery.Should().Contain("d1 -- \"DC-IN → Battery / PDB (Battery voltage)\" --> battery");
    }

    [Fact]
    public void ToMermaid_UnassignedPartWithQuotes_MarksUnwiredAndEscapesQuotes()
    {
        // Arrange
        var plan = Plan([GpsTx], unassigned: [new UnassignedPeripheral("Cam \"X\"", "no 12 V pad")]);

        // Act
        var mermaid = plan.ToMermaid();

        // Assert
        mermaid.Should().Contain("classDef unwired");
        mermaid.Should().Contain("Cam #quot;X#quot;").And.Contain(":::unwired");
        mermaid.Should().NotContain("\"X\"");
    }

    [Fact]
    public void ToMermaid_NoFlightController_RendersSingleNoteNotBrokenGraph()
    {
        // Arrange
        var plan = Plan(fc: null);

        // Act
        var mermaid = plan.ToMermaid();

        // Assert
        mermaid.Should().StartWith("flowchart LR");
        mermaid.Should().Contain("fc[\"Flight controller\"]");
    }
}
