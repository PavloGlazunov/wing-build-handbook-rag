using System.Text.Json;
using System.Text.RegularExpressions;
using WingBuildHandbook.Core.Agent;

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

    /// <summary>The outcome of one case: the facts that are missing from the answer, the forbidden ones that are in it and the components no search_docs call targeted.</summary>
    public sealed record CaseResult(bool Pass, IReadOnlyList<string> Missing, IReadOnlyList<string> Forbidden)
    {
        public IReadOnlyList<string> NotSearched { get; init; } = [];
    }

    /// <summary>
    /// Passes when every expected fact is in the answer, no forbidden fact is, and every component in <see cref="EvalCase.SearchedComponents"/>
    /// was the <c>componentId</c> of a search_docs call. <paramref name="invocations"/> are the tool calls of the case; without them
    /// a case that lists components cannot pass.
    /// </summary>
    public static CaseResult ScoreCase(string answer, EvalCase evalCase, IReadOnlyList<ToolInvocation>? invocations = null)
    {
        var (_, missing) = Score(answer, evalCase.ExpectedFacts);
        var normalizedAnswer = Normalize(answer);
        var forbidden = (evalCase.ForbiddenFacts ?? [])
            .Where(f => ContainsToken(normalizedAnswer, Normalize(f)))
            .ToList();
        var searched = SearchedComponentIds(invocations ?? []);
        var notSearched = (evalCase.SearchedComponents ?? []).Where(id => !searched.Contains(id)).ToList();
        return new CaseResult(missing.Count == 0 && forbidden.Count == 0 && notSearched.Count == 0, missing, forbidden) { NotSearched = notSearched };
    }

    private static HashSet<string> SearchedComponentIds(IReadOnlyList<ToolInvocation> invocations)
    {
        HashSet<string> ids = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (var invocation in invocations.Where(i => i.Name == ToolSchemas.SearchDocs))
        {
            try
            {
                using var input = JsonDocument.Parse(invocation.InputJson);
                if (ToolArgs.String(input.RootElement, "componentId") is { } id) ids.Add(id);
            }
            catch (JsonException)
            {
                // A call whose arguments are not JSON targeted nothing.
            }
        }
        return ids;
    }

    /// <summary>A whole token: "Tx7" is not found inside "Tx70". A token that quotes at the edge of a word is still a hit.</summary>
    private static bool ContainsToken(string text, string token) =>
        Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(token)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Normalize(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
