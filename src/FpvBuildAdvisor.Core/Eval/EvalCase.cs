using System.Text.Json;

namespace FpvBuildAdvisor.Core.Eval;

/// <summary>One line of eval/questions.jsonl: a user question and the language-neutral tokens the answer must contain.</summary>
public sealed record EvalCase(string Id, string Question, IReadOnlyList<string> ExpectedFacts)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<EvalCase> ParseJsonl(string jsonl) =>
        jsonl.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("//"))
            .Select(l => JsonSerializer.Deserialize<EvalCase>(l, Options) ?? throw new JsonException("null eval case"))
            .ToList();
}
