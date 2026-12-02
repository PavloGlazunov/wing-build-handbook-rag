using System.Text.RegularExpressions;

namespace WingBuildHandbook.Core.Eval;

/// <summary>Pass when every expected fact appears in the answer (case-insensitive, whitespace runs collapsed).</summary>
public static partial class EvalScorer
{
    public static (bool Pass, IReadOnlyList<string> Missing) Score(string answer, IReadOnlyList<string> expectedFacts)
    {
        var normalizedAnswer = Normalize(answer);
        var missing = expectedFacts
            .Where(f => !normalizedAnswer.Contains(Normalize(f), StringComparison.OrdinalIgnoreCase))
            .ToList();
        return (missing.Count == 0, missing);
    }

    /// <summary>The outcome of one case: the facts that are missing from the answer and the forbidden ones that are in it.</summary>
    public sealed record CaseResult(bool Pass, IReadOnlyList<string> Missing, IReadOnlyList<string> Forbidden);

    /// <summary>Passes when every expected fact is in the answer and no forbidden fact is.</summary>
    public static CaseResult ScoreCase(string answer, EvalCase evalCase)
    {
        var (_, missing) = Score(answer, evalCase.ExpectedFacts);
        var normalizedAnswer = Normalize(answer);
        var forbidden = (evalCase.ForbiddenFacts ?? [])
            .Where(f => ContainsToken(normalizedAnswer, Normalize(f)))
            .ToList();
        return new CaseResult(missing.Count == 0 && forbidden.Count == 0, missing, forbidden);
    }

    /// <summary>A whole token: "Tx7" is not found inside "Tx70". A token that quotes at the edge of a word is still a hit.</summary>
    private static bool ContainsToken(string text, string token) =>
        Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(token)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Normalize(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
