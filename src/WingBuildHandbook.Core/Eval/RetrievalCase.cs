using System.Text.Json;

namespace WingBuildHandbook.Core.Eval;

/// <summary>
/// One line of eval/retrieval.jsonl: a query, the language it is written in, optional search filters, the pages that
/// answer it and optional tags that group cases into slices of the report (part-number, multi-doc, ...). The same
/// question is usually present twice (en and uk) to compare cross-language retrieval.
/// </summary>
public sealed record RetrievalCase(
    string Id, string Query, string Lang, string? ComponentId, string? DocType, IReadOnlyList<PageRef> Relevant,
    IReadOnlyList<string>? Tags = null)
{
    /// <summary>The search filter the case runs with: component (componentId set), doctype, or none.</summary>
    public string Scope => ComponentId is not null ? "component" : DocType is not null ? "doctype" : "none";

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<RetrievalCase> ParseJsonl(string jsonl) =>
        jsonl.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal))
            .Select(l => JsonSerializer.Deserialize<RetrievalCase>(l, Options) ?? throw new JsonException("null retrieval case"))
            .ToList();
}
