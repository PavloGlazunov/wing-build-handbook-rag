using System.Globalization;
using System.Text;

namespace WingBuildHandbook.Domain.Wiring;

/// <summary>Text forms of a <see cref="WiringPlan"/>: a markdown table for the terminal and a Mermaid flowchart for GitHub or a web page.</summary>
public static class WiringPlanRenderer
{
    private const string BatteryTarget = "Battery / PDB";

    public static string ToMarkdown(this WiringPlan plan)
    {
        var text = new StringBuilder();
        if (plan.FlightController is not null) text.Append("**Wiring plan for ").Append(plan.FlightController).Append("**\n\n");

        if (plan.Connections.Count == 0)
        {
            text.Append("No connections planned.\n");
        }
        else
        {
            text.Append("| Device | Device pin | Target | Signal | Note |\n|---|---|---|---|---|\n");
            foreach (var c in plan.Connections)
                text.Append(CultureInfo.InvariantCulture, $"| {Cell(c.Device)} | {Cell(c.DevicePin)} | {Cell(c.Target)} | {Cell(c.Signal)} | {Cell(c.Note)} |\n");
        }

        if (plan.Unassigned.Count > 0)
        {
            text.Append("\n**Not wired**\n");
            foreach (var u in plan.Unassigned) text.Append(CultureInfo.InvariantCulture, $"- {u.Device}: {u.Reason}\n");
        }
        if (plan.Warnings.Count > 0)
        {
            text.Append("\n**Warnings**\n");
            foreach (var w in plan.Warnings) text.Append(CultureInfo.InvariantCulture, $"- {w}\n");
        }
        return text.ToString();
    }

    /// <summary>Ground wires are left out of the diagram; they are in the table.</summary>
    public static string ToMermaid(this WiringPlan plan)
    {
        var drawn = plan.Connections.Where(c => !c.Signal.StartsWith("Ground", StringComparison.OrdinalIgnoreCase)).ToList();
        var devices = plan.Connections.Select(c => c.Device).Distinct().ToList();
        var unwired = plan.Unassigned.Select(u => u.Device).Where(d => !devices.Contains(d)).Distinct().ToList();

        var text = new StringBuilder("flowchart LR\n");
        text.Append(CultureInfo.InvariantCulture, $"  fc[\"{Label(plan.FlightController ?? "Flight controller")}\"]\n");
        if (plan.Connections.Any(c => c.Target == BatteryTarget)) text.Append(CultureInfo.InvariantCulture, $"  battery[\"{BatteryTarget}\"]\n");
        foreach (var (device, i) in devices.Select((d, i) => (d, i)))
            text.Append(CultureInfo.InvariantCulture, $"  d{i}[\"{Label(device)}\"]\n");
        foreach (var (device, i) in unwired.Select((d, i) => (d, i + devices.Count)))
            text.Append(CultureInfo.InvariantCulture, $"  d{i}[\"{Label(device)}<br/>not wired\"]:::unwired\n");

        foreach (var c in drawn)
        {
            var node = $"d{devices.IndexOf(c.Device)}";
            var target = c.Target == BatteryTarget ? "battery" : "fc";
            text.Append(CultureInfo.InvariantCulture, $"  {node} -- \"{Label($"{c.DevicePin} → {c.Target} ({c.Signal})")}\" --> {target}\n");
        }
        text.Append("  classDef unwired stroke-dasharray:4 4\n");
        return text.ToString();
    }

    private static string Cell(string value) => value.Replace("|", "\\|").ReplaceLineEndings(" ");

    /// <summary>Quotes cannot appear inside a quoted Mermaid label; its entity form can.</summary>
    private static string Label(string value) => value.Replace("\"", "#quot;").ReplaceLineEndings(" ");
}
