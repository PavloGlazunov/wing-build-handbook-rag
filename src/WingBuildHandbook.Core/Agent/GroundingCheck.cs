using System.Text.RegularExpressions;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Core.Agent;

/// <summary>What an answer states that the retrieved chunks do not back up.</summary>
public sealed record GroundingReport(IReadOnlyList<string> UnresolvedCitations, IReadOnlyList<string> UnsupportedTokens)
{
    public bool IsClean => UnresolvedCitations.Count == 0 && UnsupportedTokens.Count == 0;
}

/// <summary>
/// Deterministic check of an answer against the chunks search_docs returned in the conversation: every
/// <c>[source p.N]</c> citation must point at a retrieved page, and every pad-like name (TX5, UART2, 4V5) must
/// occur in retrieved text or in text a tool such as plan_wiring returned. It catches invented citations and pad names; it cannot tell whether a correctly
/// cited page really says what the answer claims.
/// </summary>
public static partial class GroundingCheck
{
    public static GroundingReport Check(string answer, IReadOnlyList<DocChunk> retrieved, IReadOnlyList<string>? otherSources = null)
    {
        var unresolved = Citation().Matches(answer)
            .Where(m => !IsRetrieved(m.Groups["label"].Value, int.Parse(m.Groups["page"].Value), retrieved))
            .Select(m => m.Value)
            .Distinct()
            .ToList();

        var unsupported = PadName().Matches(answer)
            .Select(m => m.Value)
            .DistinctBy(t => t.ToUpperInvariant())
            .Where(t => !IsInRetrievedText(t, retrieved, otherSources ?? []))
            .ToList();

        return new GroundingReport(unresolved, unsupported);
    }

    /// <summary>The model shortens file names ("F405" for "F405-WTE_Manual.pdf"), so either name may contain the other.</summary>
    private static bool IsRetrieved(string label, int page, IReadOnlyList<DocChunk> retrieved)
    {
        var key = Alphanumeric(label);
        if (key.Length == 0) return false;
        return retrieved.Any(c =>
        {
            var source = Alphanumeric(c.Source);
            return c.Page == page && (source.Contains(key) || key.Contains(source));
        });
    }

    private static bool IsInRetrievedText(string token, IReadOnlyList<DocChunk> retrieved, IReadOnlyList<string> otherSources)
    {
        // A datasheet that labels pads TX5/RX5 supports "UART5" even when it never spells the word out.
        var uart = UartNumber().Match(token);
        string[] accepted = uart.Success
            ? [token, "TX" + uart.Groups[1].Value, "RX" + uart.Groups[1].Value]
            : [token];
        return retrieved.Select(c => c.Text).Concat(otherSources)
            .Any(text => accepted.Any(a => text.Contains(a, StringComparison.OrdinalIgnoreCase)));
    }

    private static string Alphanumeric(string text) =>
        new string(text.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    [GeneratedRegex(@"\[(?<label>[^\[\]]+?)\s+p\.\s*(?<page>\d+)\]")]
    private static partial Regex Citation();

    [GeneratedRegex(@"\b(?:TX\d+|RX\d+|UART\d+|\dV\d)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PadName();

    [GeneratedRegex(@"^UART(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex UartNumber();
}
