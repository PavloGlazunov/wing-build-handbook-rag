using System.Text.RegularExpressions;

namespace WingBuildHandbook.Core.Ingest.Tables;

public static partial class MarkdownTable
{
    public static string Render(TableBlock block) => block switch
    {
        TableGrid grid => RenderGrid(grid),
        TableNote note => note.Text,
        _ => throw new ArgumentException($"Unknown table block {block.GetType().Name}", nameof(block)),
    };

    /// <summary>A pipe-table whose first row is the header; true for any text this renders, see <see cref="IsTable"/>.</summary>
    private static string RenderGrid(TableGrid grid)
    {
        if (grid.Rows.Count == 0) return "";
        var columns = grid.Rows[0].Count;
        var lines = grid.Rows.Select(r => "| " + string.Join(" | ", r.Select(Cell)) + " |").ToList();
        lines.Insert(1, "|" + string.Concat(Enumerable.Repeat("---|", columns)));
        return string.Join('\n', lines);
    }

    private static string Cell(string text) => Whitespace().Replace(text, " ").Trim().Replace("|", "\\|");

    /// <summary>Whether the paragraph is a pipe-table as <see cref="Render"/> writes it: a header row, the separator, then rows.</summary>
    public static bool IsTable(string paragraph)
    {
        var lines = paragraph.Split('\n');
        return lines.Length >= 2 && lines.All(l => l.StartsWith('|')) && Separator().IsMatch(lines[1]);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^\|(---\|)+$")]
    private static partial Regex Separator();
}
