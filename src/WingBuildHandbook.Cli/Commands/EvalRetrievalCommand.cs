using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Core.Eval;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.Rerank;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Infrastructure.Embeddings;
using WingBuildHandbook.Rerank.Tei;

namespace WingBuildHandbook.Cli.Commands;

/// <summary>
/// eval-retrieval [path/to/retrieval.jsonl] [--top 5] [--mode dense|hybrid|auto] [--no-diagrams] [--rerank] [--route] [--expand] [--expand-sparse] [--report file.md] — measures how
/// well search finds the labelled pages. Embeddings only: Claude is not called. --no-diagrams drops diagram chunks from the
/// ranking, to show what the vision transcriptions add. --rerank reorders the first-stage candidates with the local cross-encoder
/// (.\podman\rerank.ps1). --route filters a case with no componentId and no docType to the one catalog component its query names
/// (what search_docs does in the agent). --expand appends the English terms of a Ukrainian query's glossary words (QueryGlossary,
/// what search_docs does when the model sends no English wording). --expand-sparse appends them to the hybrid sparse text only; the
/// dense query stays as written. --report writes the run as the markdown block EVALS.md keeps.
/// </summary>
public static class EvalRetrievalCommand
{
    /// <summary>With --no-diagrams, fetch more than k hits so enough non-diagram chunks remain after filtering.</summary>
    private const int OverfetchFactor = 4;

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        // The value after --top / --mode / --report is not the file path.
        var path = args.Skip(1).Where((a, i) => !a.StartsWith("--", StringComparison.Ordinal) && (i == 0 || args[i] is not ("--top" or "--mode" or "--report")))
                       .FirstOrDefault() ?? Path.Combine("eval", "retrieval.jsonl");
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"retrieval eval file not found: {path}");
            return 2;
        }

        // Checked before the run: a bad --report must not cost an embedding run first.
        string? reportPath = null;
        if (args.Contains("--report"))
        {
            reportPath = Option(args, "--report");
            if (reportPath is null || reportPath.StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("--report needs a file path, e.g. --report run.md");
                return 2;
            }
            if (Path.GetDirectoryName(Path.GetFullPath(reportPath)) is { } reportDir) Directory.CreateDirectory(reportDir);
        }

        var k = int.TryParse(Option(args, "--top"), out var n) ? n : 5;
        var noDiagrams = args.Contains("--no-diagrams");
        var rerank = args.Contains("--rerank");
        var expand = args.Contains("--expand");
        var expandSparse = args.Contains("--expand-sparse");
        // auto: a query that names a part number or a setting goes to hybrid, every other one stays dense (PartNumberDetector,
        // which skips the names of catalog components: a board name is on every page of its documents).
        var auto = string.Equals(Option(args, "--mode"), "auto", StringComparison.OrdinalIgnoreCase);
        var catalogRouter = auto || args.Contains("--route") ? new ComponentRouter(services.GetRequiredService<CatalogStore>().All) : null;
        var router = args.Contains("--route") ? catalogRouter : null;
        var mode = !auto && Option(args, "--mode") is { } m ? Enum.Parse<SearchMode>(m, ignoreCase: true) : SearchMode.Dense;
        var cases = RetrievalCase.ParseJsonl(await File.ReadAllTextAsync(path, ct));
        var embedder = services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
        var store = services.GetRequiredService<IDocStore>();
        var reranker = rerank ? services.GetRequiredService<IReranker>() : null;
        var candidates = Math.Max(k, services.GetRequiredService<TeiOptions>().Candidates);

        // The evaluator runs cases one after another, so a plain counter is enough. Progress goes to stderr: a reranked
        // run takes an hour and prints nothing else until the end.
        var done = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        async Task<IReadOnlyList<PageRef>> Search(RetrievalCase c, CancellationToken token)
        {
            var started = clock.Elapsed;
            var ranked = await SearchCore(c, token);
            Console.Error.WriteLine($"[{++done}/{cases.Count}] {c.Id} {(clock.Elapsed - started).TotalSeconds:0.0}s (elapsed {clock.Elapsed:hh\\:mm\\:ss})");
            return ranked;
        }

        async Task<IReadOnlyList<PageRef>> SearchCore(RetrievalCase c, CancellationToken token)
        {
            var query = expand ? QueryGlossary.Expand(c.Query) : c.Query;
            var vector = await embedder.EmbedQueryAsync(query, token);
            var sparseText = expandSparse ? QueryGlossary.Expand(c.Query) : null;
            DocType? docType = c.DocType is { } t ? Enum.Parse<DocType>(t, ignoreCase: true) : null;
            // Reranking needs a wider first stage; diagrams are dropped before it so the cross-encoder only sees what is ranked.
            var fetch = reranker is not null ? candidates : noDiagrams ? k * OverfetchFactor : k;
            var componentId = c.ComponentId ?? (docType is null ? router?.Route(c.Query) : null);
            var searchMode = auto && PartNumberDetector.Matches(c.Query, catalogRouter!.IsName) ? SearchMode.Hybrid : mode;
            IReadOnlyList<SearchHit> hits = await store.SearchAsync(new SearchQuery(vector, query, docType, componentId, fetch, searchMode) { SparseText = sparseText }, token);
            // Like search_docs, a routed search that finds nothing is repeated without the filter. Unlike it, the case has one wording to
            // route on; the agent also has the model's English rewrite.
            if (hits.Count == 0 && componentId != c.ComponentId)
                hits = await store.SearchAsync(new SearchQuery(vector, query, docType, null, fetch, searchMode) { SparseText = sparseText }, token);
            hits = hits.Where(h => !noDiagrams || h.Chunk.DocType != DocType.Diagram).ToList();
            if (reranker is not null) hits = await reranker.RerankAsync(query, hits, token);
            return hits
                .Take(k)
                .Select(h => new PageRef(h.Chunk.Source, h.Chunk.Page))
                .ToList();
        }

        var modeLabel = (auto ? "auto" : mode.ToString().ToLowerInvariant()) + (rerank ? "+rerank" : "") + (router is not null ? "+route" : "") + (expand ? "+expand" : "") + (expandSparse ? "+expand-sparse" : "");
        var embeddings = services.GetRequiredService<EmbeddingInfo>();
        Console.WriteLine($"embeddings: {embeddings}");
        var summary = await RetrievalEvaluator.RunAsync(cases, Search, k, ct);

        Console.WriteLine($"retrieval eval: {modeLabel}, top {k}{(noDiagrams ? ", diagrams excluded" : "")}, embeddings {embeddings.Provider} {embeddings.Model}");
        Console.WriteLine($"{"id",-28} {"lang",-5} {"recall",-7} {"rr",-5} first hit");
        foreach (var r in summary.Results)
        {
            var firstHit = r.Ranked.FirstOrDefault(h => r.Case.Relevant.Any(x => string.Equals(x.Source, h.Source, StringComparison.OrdinalIgnoreCase) && x.Page == h.Page));
            Console.WriteLine($"{r.Case.Id,-28} {r.Case.Lang,-5} {r.Recall,-7:0.00} {r.ReciprocalRank,-5:0.00} {(firstHit is null ? "-" : $"{firstHit.Source} p.{firstHit.Page}")}");
        }

        Console.WriteLine();
        Console.WriteLine($"{"set",-6} {"cases",-6} {"recall@" + k,-9} MRR");
        foreach (var lang in summary.Results.Select(r => r.Case.Lang).Distinct().Order().Cast<string?>().Append(null))
        {
            var a = summary.For(lang);
            Console.WriteLine($"{lang ?? "all",-6} {a.Count,-6} {a.MeanRecall,-9:0.00} {a.Mrr:0.00}");
        }
        if (auto) PrintRoutingConfusion(summary.Results.Select(r => r.Case), catalogRouter!.IsName);
        Console.WriteLine($"embeddings: {embeddings}");

        if (reportPath is not null)
        {
            var run = new RetrievalRunInfo(
                DateOnly.FromDateTime(TimeProvider.System.GetLocalNow().DateTime), GitCommit(), $"{embeddings.Provider} {embeddings.Model}",
                await store.CountAsync(ct), modeLabel, k, noDiagrams);
            await File.WriteAllTextAsync(reportPath, RetrievalReport.Markdown(summary, run), ct);
            Console.WriteLine($"report: {reportPath}");
        }
        return 0;
    }

    /// <summary>How the detector's hybrid/dense choice compares with the `part-number` tag, so a gain can be traced to routing and not to noise.</summary>
    private static void PrintRoutingConfusion(IEnumerable<RetrievalCase> cases, Func<string, bool> isComponentName)
    {
        var rows = cases.Select(c => (c.Id, Routed: PartNumberDetector.Matches(c.Query, isComponentName), Tagged: c.Tags?.Contains("part-number") == true)).ToList();
        var falsePositives = rows.Where(r => r.Routed && !r.Tagged).Select(r => r.Id).ToList();
        var falseNegatives = rows.Where(r => !r.Routed && r.Tagged).Select(r => r.Id).ToList();
        Console.WriteLine();
        Console.WriteLine($"routing: {rows.Count(r => r.Routed)} hybrid, {rows.Count(r => !r.Routed)} dense; vs part-number tag: TP {rows.Count(r => r.Routed && r.Tagged)}, FP {falsePositives.Count}, FN {falseNegatives.Count}");
        if (falsePositives.Count > 0) Console.WriteLine($"  routed to hybrid without the tag: {string.Join(", ", falsePositives)}");
        if (falseNegatives.Count > 0) Console.WriteLine($"  tagged part-number but dense: {string.Join(", ", falseNegatives)}");
    }

    /// <summary>
    /// Short commit id, with -dirty when the working tree has changes (untracked files count: a new label set is one);
    /// "unknown" outside a git checkout.
    /// </summary>
    private static string GitCommit()
    {
        var commit = Git("describe --always");
        if (string.IsNullOrEmpty(commit)) return "unknown";
        return string.IsNullOrEmpty(Git("status --porcelain")) ? commit : commit + "-dirty";
    }

    /// <summary>Runs git quietly (stderr is captured, not echoed); null when it fails or is not installed.</summary>
    private static string? Git(string arguments)
    {
        try
        {
            using var git = Process.Start(new ProcessStartInfo("git", arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (git is null) return null;
            var stderr = git.StandardError.ReadToEndAsync();
            var output = git.StandardOutput.ReadToEnd().Trim();
            git.WaitForExit();
            stderr.GetAwaiter().GetResult();
            return git.ExitCode == 0 ? output : null;
        }
        catch (Win32Exception)
        {
            return null; // git is not installed
        }
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
