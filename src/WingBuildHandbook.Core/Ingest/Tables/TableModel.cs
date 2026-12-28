namespace WingBuildHandbook.Core.Ingest.Tables;

/// <summary>An axis-aligned ruling (a table border) in PDF page coordinates: origin bottom-left, y grows upwards.</summary>
public readonly record struct RulingLine(double X1, double Y1, double X2, double Y2);

/// <summary>A word and its box, in the same page coordinates as <see cref="RulingLine"/>.</summary>
public readonly record struct TableWord(string Text, double Left, double Bottom, double Right, double Top)
{
    public double CenterX => (Left + Right) / 2;
    public double CenterY => (Bottom + Top) / 2;
}

/// <summary>One piece of a detected table: a grid of rows (the first is the header) or a full-width note row.</summary>
public abstract record TableBlock;

public sealed record TableGrid(IReadOnlyList<IReadOnlyList<string>> Rows) : TableBlock;

public sealed record TableNote(string Text) : TableBlock;

/// <summary>A ruled table: its box on the page and its content as blocks, top to bottom.</summary>
public sealed record DetectedTable(double Left, double Bottom, double Right, double Top, IReadOnlyList<TableBlock> Blocks)
{
    public bool Contains(TableWord word) =>
        word.CenterX >= Left && word.CenterX <= Right && word.CenterY >= Bottom && word.CenterY <= Top;

    public string ToMarkdown() => string.Join("\n\n", Blocks.Select(MarkdownTable.Render));
}
