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
/// occur in retrieved text or in text a tool such as plan_wiring returned. With <c>stated</c> (every tool result and what the user
/// wrote) it also flags a voltage or current (<c>5 V</c>, <c>3 A</c>) whose number appears in none of those texts and a
/// component id (<c>matek-f405-wte</c>) that no tool or document mentions. It catches invented citations, pads,
/// numbers and ids; it cannot tell whether a correctly cited page really says what the answer claims, and a number
/// the model computed itself (other than a LiPo pack voltage) shows up as a warning.
/// </summary>
public static partial class GroundingCheck
{
    /// <summary>Volts per cell of the packs people state (LiPo nominal and full, LiHV nominal and full); a pack of n cells is not an invented number.</summary>
    private static readonly double[] CellVolts = [3.6, 3.7, 3.8, 4.2, 4.35];

    public static GroundingReport Check(
        string answer, IReadOnlyList<DocChunk> retrieved, IReadOnlyList<string>? otherSources = null, IReadOnlyList<string>? stated = null)
    {
        var unresolved = Citation().Matches(answer)
            .Where(m => !IsRetrieved(m.Groups["label"].Value, int.Parse(m.Groups["page"].Value, System.Globalization.CultureInfo.InvariantCulture), retrieved))
            .Select(m => m.Value)
            .Distinct()
            .ToList();

        var unsupported = PadName().Matches(answer)
            .Select(m => m.Value)
            .DistinctBy(t => t.ToUpperInvariant())
            .Where(t => !IsInRetrievedText(t, retrieved, otherSources ?? []))
            .ToList();

        if (stated is not null)
        {
            var texts = retrieved.Select(c => c.Text).Concat(otherSources ?? []).Concat(stated).ToList();
            unsupported.AddRange(UnsupportedNumbers(answer, texts));
            unsupported.AddRange(UnsupportedIds(Citation().Replace(answer, " "), retrieved, texts));
        }

        return new GroundingReport(unresolved, unsupported);
    }

    private static IEnumerable<string> UnsupportedNumbers(string answer, IReadOnlyList<string> texts)
    {
        var known = texts.SelectMany(t => Number().Matches(t)).Select(m => Parse(m.Value)).ToHashSet();
        return ElectricalValue().Matches(answer)
            .Where(m => !IsKnown(Parse(m.Groups["n"].Value), known))
            .Select(m => $"{m.Groups["n"].Value} {char.ToUpperInvariant(m.Groups["unit"].Value[0])}")
            .Distinct();
    }

    private static bool IsKnown(double value, HashSet<double> known) =>
        known.Contains(value) || CellVolts.Any(cell => Enumerable.Range(1, 14).Any(n => Math.Abs(n * cell - value) < 0.051));

    private static double Parse(string number) =>
        Math.Round(double.Parse(number.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture), 3);

    private static IEnumerable<string> UnsupportedIds(string answer, IReadOnlyList<DocChunk> retrieved, List<string> texts)
    {
        // Where an id can legitimately come from: any text above, a retrieved chunk's component or file name.
        var names = retrieved.SelectMany(c => new[] { c.ComponentId, c.Source }).OfType<string>();
        var haystack = texts.Concat(names).ToList();
        return ComponentId().Matches(answer)
            .Select(m => m.Value)
            .DistinctBy(t => t.ToLowerInvariant())
            .Where(t => t.Any(char.IsDigit))
            .Where(t => !haystack.Any(text => text.Contains(t, StringComparison.OrdinalIgnoreCase)));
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

    /// <summary>A number in a source text. Digits glued to a letter (TX5, F405, the 5 of 4V5) belong to a name, not to a quantity.</summary>
    [GeneratedRegex(@"(?<![\w.,])\d+(?:[.,]\d+)?")]
    private static partial Regex Number();

    /// <summary>A number with volts or amps after it: Latin V/A or Cyrillic В/А, upper case only. "4V5" (a pad) does not match.</summary>
    [GeneratedRegex(@"(?<![\w.,])(?<n>\d+(?:[.,]\d+)?)\s?(?<unit>[VAВА])(?![\w])")]
    private static partial Regex ElectricalValue();

    /// <summary>Catalog-style ids: lower case words joined by hyphens, three or more of them, starting with a letter (matek-f405-wte, upload-stack-esc).</summary>
    [GeneratedRegex(@"(?<![\w-])[a-z][a-z0-9]*(?:-[a-z0-9]+){2,}(?![\w-])", RegexOptions.IgnoreCase)]
    private static partial Regex ComponentId();
}
