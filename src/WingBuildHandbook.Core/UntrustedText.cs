namespace WingBuildHandbook.Core;

/// <summary>Text that came from a document or a file name the user attached and is shown to a model as a value, never as an instruction.</summary>
public static class UntrustedText
{
    public const int DefaultMaxLength = 60;

    /// <summary>
    /// One harmless line: control characters, <c>[</c>, <c>]</c> and backticks become spaces (so the text cannot close a bracketed
    /// note, open a code block or start a new line), runs of spaces collapse, and anything past <paramref name="maxLength"/> is cut.
    /// </summary>
    public static string Clean(string text, int maxLength = DefaultMaxLength)
    {
        var kept = new string(text.Select(c => char.IsControl(c) || c is '[' or ']' or '`' ? ' ' : c).ToArray());
        kept = string.Join(' ', kept.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return kept.Length <= maxLength ? kept : kept[..maxLength] + "…";
    }
}
