using System.Text.RegularExpressions;

namespace WingBuildHandbook.Core.VectorStore;

/// <summary>
/// Spots a query that names an exact identifier (a part number such as <c>SAM-M10Q-00B</c> or <c>ME6206</c>, a CLI setting such as
/// <c>fw_iterm_throw_limit</c>): those are the queries where whole-term matching beats dense embeddings, so they go to hybrid search and the rest stays dense.
/// A token is an identifier when it is Latin, at least <see cref="MinLength"/> letters and digits long, and either contains an underscore or
/// mixes letters with at least two digits. <c>F405</c>, <c>TX5</c>, <c>4V5</c>, <c>UART1</c>, <c>433</c> and <c>2.4</c> are too short or too plain to count.
/// </summary>
public static partial class PartNumberDetector
{
    /// <summary>Fewest letters and digits (separators not counted) in an identifier.</summary>
    public const int MinLength = 5;

    /// <summary>Letters and digits, optionally joined by single hyphens or underscores; the same chains <see cref="SparseEncoder"/> keeps whole.</summary>
    [GeneratedRegex("[A-Za-z0-9]+(?:[-_][A-Za-z0-9]+)*")]
    private static partial Regex Token();

    /// <summary>
    /// True when <paramref name="query"/> holds an identifier. <paramref name="isComponentName"/> (<c>ComponentRouter.IsName</c>) skips a token that is the
    /// name of a catalog component: "F405-WTE" looks like a part number but is on every page of its documents, so as a whole term it separates nothing.
    /// </summary>
    public static bool Matches(string query, Func<string, bool>? isComponentName = null) => Identifiers(query, isComponentName).Count > 0;

    /// <summary>The identifiers of <paramref name="query"/> as written, each once, in order; see <see cref="Matches"/> for what counts.</summary>
    public static IReadOnlyList<string> Identifiers(string query, Func<string, bool>? isComponentName = null)
    {
        List<string> found = [];
        foreach (var match in Token().EnumerateMatches(query))
        {
            var token = query.AsSpan(match.Index, match.Length);
            if (!IsIdentifier(token)) continue;
            var text = token.ToString();
            if (isComponentName?.Invoke(text) != true && !found.Contains(text, StringComparer.OrdinalIgnoreCase)) found.Add(text);
        }
        return found;
    }

    private static bool IsIdentifier(ReadOnlySpan<char> token)
    {
        int letters = 0, digits = 0;
        var underscore = false;
        foreach (var c in token)
        {
            if (char.IsAsciiLetter(c)) letters++;
            else if (char.IsAsciiDigit(c)) digits++;
            else if (c == '_') underscore = true;
        }
        if (letters + digits < MinLength || letters == 0) return false;
        return underscore || digits >= 2;
    }
}
