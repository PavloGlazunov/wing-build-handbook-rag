namespace WingBuildHandbook.Core.Ingest.Tables;

/// <summary>Words on one baseline, left to right. <paramref name="Y"/> is the mean vertical centre.</summary>
public sealed record TextLine(double Y, string Text);

public static class TextLines
{
    /// <summary>
    /// Groups words into lines, top line first. A word joins the current line when its vertical centre is within half its height
    /// of the line's mean centre, so a slightly raised or lowered glyph run stays on its line while the next row (a full line
    /// height away) does not.
    /// </summary>
    public static IReadOnlyList<TextLine> Group(IEnumerable<TableWord> words)
    {
        List<List<TableWord>> lines = [];
        foreach (var word in words.OrderByDescending(w => w.CenterY))
        {
            if (lines.Count > 0 && Math.Abs(word.CenterY - lines[^1].Average(w => w.CenterY)) <= (word.Top - word.Bottom) / 2)
                lines[^1].Add(word);
            else
                lines.Add([word]);
        }
        return lines
            .Select(line => new TextLine(line.Average(w => w.CenterY), string.Join(' ', line.OrderBy(w => w.Left).Select(w => w.Text))))
            .ToList();
    }
}
