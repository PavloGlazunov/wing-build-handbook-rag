using System.Globalization;
using System.Text;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Targets;

/// <summary>Markdown report of a <see cref="TargetCrossCheck"/> run, for the terminal or a file.</summary>
public static class TargetReportRenderer
{
    public static string Render(Component component, string inavTag, TargetDefinition target, IReadOnlyList<TargetFinding> findings)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"## {Cell(component.Id)} ({Cell(component.Name)}) vs iNav target {Cell(target.Name)} @ {Cell(inavTag)}\n\n");
        if (target.HasConditionals)
            text.Append("Note: the target uses `#if` / `#ifdef` / `#ifndef`; its UARTs, I2C buses and timers are a union over every branch, so a match may hold for only one board variant.\n\n");

        text.Append("| Check | Verdict | Detail |\n|---|---|---|\n");
        foreach (var f in findings)
            text.Append(CultureInfo.InvariantCulture, $"| {Cell(f.Check)} | {f.Verdict} | {Cell(DetailWithMissing(f))} |\n");
        return text.ToString();
    }

    private static string DetailWithMissing(TargetFinding finding) =>
        finding.MissingFields is { Count: > 0 } missing
            ? $"{finding.Detail} Missing catalog fields: {string.Join(", ", missing.Select(m => $"{m.ComponentId}.{m.Field}"))}."
            : finding.Detail;

    private static string Cell(string value) => value.Replace("|", "\\|").ReplaceLineEndings(" ");
}
