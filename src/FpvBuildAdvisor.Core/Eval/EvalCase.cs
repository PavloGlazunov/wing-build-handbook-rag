using System.Text.Json;

namespace FpvBuildAdvisor.Core.Eval;

/// <summary>One line of eval/questions.jsonl: a user question and the language-neutral tokens the answer must contain.</summary>
public sealed record EvalCase(string Id, string Question, IReadOnlyList<string> ExpectedFacts)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Keeps the cases whose id is listed (case-insensitive), in file order; no ids keeps all. An unknown id is an error.</summary>
    public static IReadOnlyList<EvalCase> Filter(IReadOnlyList<EvalCase> cases, IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return cases;
        var unknown = ids.Where(id => !cases.Any(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))).ToList();
        if (unknown.Count > 0)
            throw new ArgumentException($"unknown eval case id(s): {string.Join(", ", unknown)}; valid ids: {string.Join(", ", cases.Select(c => c.Id))}");
        return cases.Where(c => ids.Contains(c.Id, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    public static IReadOnlyList<EvalCase> ParseJsonl(string jsonl) =>
        jsonl.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("//"))
            .Select(l => JsonSerializer.Deserialize<EvalCase>(l, Options) ?? throw new JsonException("null eval case"))
            .ToList();
}
