namespace WingBuildHandbook.Core.Ingest;

/// <summary>The markdown headings in force while reading a page top to bottom: "Wiring &gt; VTX &gt; Audio".</summary>
internal sealed class HeadingPath
{
    private readonly List<(int Level, string Title)> _path = [];

    /// <summary>Titles joined with " &gt; ", null before the first heading.</summary>
    public string? Current => _path.Count == 0 ? null : string.Join(" > ", _path.Select(h => h.Title));

    /// <summary>Takes a paragraph; when it is a heading it replaces every heading of the same or a deeper level.</summary>
    public void Enter(string paragraph)
    {
        if (!IsHeading(paragraph)) return;
        var level = paragraph.TakeWhile(c => c == '#').Count();
        var title = paragraph.Split('\n', 2)[0][level..].Trim(); // first line only, when body text follows the heading
        _path.RemoveAll(h => h.Level >= level);
        _path.Add((level, title));
    }

    public static bool IsHeading(string paragraph)
    {
        var level = paragraph.TakeWhile(c => c == '#').Count();
        return level is >= 1 and <= 6 && paragraph.Length > level && paragraph[level] == ' ';
    }
}
