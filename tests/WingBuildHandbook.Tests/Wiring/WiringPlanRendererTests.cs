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
    public void Markdown_has_a_table_with_one_row_per_connection()
    {
        var markdown = Plan([GpsTx, GpsPower]).ToMarkdown();

        markdown.Should().Contain("| Device | Device pin | Target | Signal | Note |");
        markdown.Should().Contain("| GPS | TX | Rx5 | UART5 data | crossed: device TX to controller RX |");
        markdown.Should().Contain("| GPS | 5V | 5V | 5 V power |  |");
    }

    [Fact]
    public void Markdown_escapes_pipes_so_a_cell_cannot_break_the_table()
    {
        var markdown = Plan([new WireConnection("A|B", "TX", "Rx1", "UART1 data", "x|y")]).ToMarkdown();

        markdown.Should().Contain("| A\\|B | TX | Rx1 | UART1 data | x\\|y |");
    }

    [Fact]
    public void Markdown_lists_unassigned_parts_and_warnings()
    {
        var markdown = Plan([GpsTx], ["Pinouts not verified against the datasheets: GPS."],
            [new UnassignedPeripheral("VTX", "no free UART on F405")]).ToMarkdown();

        markdown.Should().Contain("Not wired").And.Contain("VTX: no free UART on F405");
        markdown.Should().Contain("Warnings").And.Contain("Pinouts not verified against the datasheets: GPS.");
    }

    [Fact]
    public void Markdown_without_connections_says_so_instead_of_printing_an_empty_table()
    {
        var markdown = Plan(warnings: ["No flight controller in the parts list"]).ToMarkdown();

        markdown.Should().Contain("No connections planned").And.NotContain("| Device |");
        markdown.Should().Contain("No flight controller in the parts list");
    }

    [Fact]
    public void Markdown_omits_empty_sections()
    {
        var markdown = Plan([GpsTx]).ToMarkdown();

        markdown.Should().NotContain("Warnings").And.NotContain("Not wired");
    }

    [Fact]
    public void Mermaid_draws_the_flight_controller_and_one_edge_per_signal_connection()
    {
        var mermaid = Plan([GpsTx, GpsPower]).ToMermaid();

        mermaid.Should().StartWith("flowchart LR");
        mermaid.Should().Contain("fc[\"F405\"]");
        mermaid.Should().Contain("d0[\"GPS\"]");
        mermaid.Should().Contain("d0 -- \"TX → Rx5 (UART5 data)\" --> fc");
        mermaid.Should().Contain("d0 -- \"5V → 5V (5 V power)\" --> fc");
    }

    [Fact]
    public void Mermaid_leaves_ground_wires_out_of_the_diagram()
    {
        Plan([GpsTx, GpsGround]).ToMermaid().Should().NotContain("Ground");
    }

    [Fact]
    public void Mermaid_adds_a_battery_node_only_when_a_part_connects_to_it()
    {
        Plan([GpsTx]).ToMermaid().Should().NotContain("battery");

        var withBattery = Plan([GpsTx, VtxPower]).ToMermaid();
        withBattery.Should().Contain("battery[\"Battery / PDB\"]");
        withBattery.Should().Contain("d1 -- \"DC-IN → Battery / PDB (Battery voltage)\" --> battery");
    }

    [Fact]
    public void Mermaid_marks_unassigned_parts_and_escapes_quotes()
    {
        var mermaid = Plan([GpsTx], unassigned: [new UnassignedPeripheral("Cam \"X\"", "no 12 V pad")]).ToMermaid();

        mermaid.Should().Contain("classDef unwired");
        mermaid.Should().Contain("Cam #quot;X#quot;").And.Contain(":::unwired");
        mermaid.Should().NotContain("\"X\"");
    }

    [Fact]
    public void Mermaid_with_no_flight_controller_is_a_single_note_not_a_broken_graph()
    {
        var mermaid = Plan(fc: null).ToMermaid();

        mermaid.Should().StartWith("flowchart LR");
        mermaid.Should().Contain("fc[\"Flight controller\"]");
    }
}
