using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Core.Eval;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Infrastructure.Embeddings;

namespace WingBuildHandbook.Cli.Commands;

/// <summary>
/// eval-retrieval [path/to/retrieval.jsonl] [--top 5] [--mode dense|hybrid] [--no-diagrams] — measures how well search finds the labelled
/// pages. Embeddings only: Claude is not called. --no-diagrams drops diagram chunks from the ranking, to show what
/// the vision transcriptions add.
/// </summary>
public static class EvalRetrievalCommand
{
    /// <summary>With --no-diagrams, fetch more than k hits so enough non-diagram chunks remain after filtering.</summary>
    private const int OverfetchFactor = 4;

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        // The value after --top / --mode is not the file path.
        var path = args.Skip(1).Where((a, i) => !a.StartsWith("--") && (i == 0 || args[i] is not ("--top" or "--mode")))
                       .FirstOrDefault() ?? Path.Combine("eval", "retrieval.jsonl");
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"retrieval eval file not found: {path}");
            return 2;
        }

        var k = int.TryParse(Option(args, "--top"), out var n) ? n : 5;
        var noDiagrams = args.Contains("--no-diagrams");
        var mode = Option(args, "--mode") is { } m ? Enum.Parse<SearchMode>(m, ignoreCase: true) : SearchMode.Dense;
        var cases = RetrievalCase.ParseJsonl(await File.ReadAllTextAsync(path, ct));
        var embedder = services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
        var store = services.GetRequiredService<IDocStore>();

        async Task<IReadOnlyList<PageRef>> Search(RetrievalCase c, CancellationToken token)
        {
            var vector = await embedder.EmbedQueryAsync(c.Query, token);
            DocType? docType = c.DocType is { } t ? Enum.Parse<DocType>(t, ignoreCase: true) : null;
            var hits = await store.SearchAsync(new SearchQuery(vector, c.Query, docType, c.ComponentId, noDiagrams ? k * OverfetchFactor : k, mode), token);
            return hits
                .Where(h => !noDiagrams || h.Chunk.DocType != DocType.Diagram)
                .Take(k)
                .Select(h => new PageRef(h.Chunk.Source, h.Chunk.Page))
                .ToList();
        }

        var embeddings = services.GetRequiredService<EmbeddingInfo>();
        Console.WriteLine($"embeddings: {embeddings}");
        var summary = await RetrievalEvaluator.RunAsync(cases, Search, k, ct);

        Console.WriteLine($"retrieval eval: {mode.ToString().ToLowerInvariant()}, top {k}{(noDiagrams ? ", diagrams excluded" : "")}, embeddings {embeddings.Provider} {embeddings.Model}");
        Console.WriteLine($"{"id",-22} {"lang",-5} {"recall",-7} {"rr",-5} first hit");
        foreach (var r in summary.Results)
        {
            var firstHit = r.Ranked.FirstOrDefault(h => r.Case.Relevant.Any(x => string.Equals(x.Source, h.Source, StringComparison.OrdinalIgnoreCase) && x.Page == h.Page));
            Console.WriteLine($"{r.Case.Id,-22} {r.Case.Lang,-5} {r.Recall,-7:0.00} {r.ReciprocalRank,-5:0.00} {(firstHit is null ? "-" : $"{firstHit.Source} p.{firstHit.Page}")}");
        }

        Console.WriteLine();
        Console.WriteLine($"{"set",-6} {"cases",-6} {"recall@" + k,-9} MRR");
        foreach (var lang in summary.Results.Select(r => r.Case.Lang).Distinct().Order().Cast<string?>().Append(null))
        {
            var a = summary.For(lang);
            Console.WriteLine($"{lang ?? "all",-6} {a.Count,-6} {a.MeanRecall,-9:0.00} {a.Mrr:0.00}");
        }
        Console.WriteLine($"embeddings: {embeddings}");
        return 0;
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
