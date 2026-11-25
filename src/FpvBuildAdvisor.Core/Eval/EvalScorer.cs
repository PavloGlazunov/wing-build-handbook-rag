using System.Text.RegularExpressions;

namespace FpvBuildAdvisor.Core.Eval;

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

    private static string Normalize(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
