using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Infrastructure.Embeddings;

namespace WingBuildHandbook.Cli.Commands;

/// <summary>Debug retrieval: search "query" [--type datasheet|guide|diagram] [--component id] [--top N] [--mode dense|hybrid]</summary>
public static class SearchCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        var query = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        if (query is null)
        {
            Console.Error.WriteLine("usage: search \"<query>\" [--type datasheet|guide|diagram] [--component <id>] [--top 5] [--mode dense|hybrid]");
            return 2;
        }

        DocType? docType = Option(args, "--type") is { } t ? Enum.Parse<DocType>(t, ignoreCase: true) : null;
        var componentId = Option(args, "--component");
        var topK = int.TryParse(Option(args, "--top"), out var n) ? n : 5;
        var mode = Option(args, "--mode") is { } m ? Enum.Parse<SearchMode>(m, ignoreCase: true) : SearchMode.Dense;

        Console.WriteLine($"embeddings: {services.GetRequiredService<EmbeddingInfo>()}");
        var vector = await services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>().EmbedQueryAsync(query, ct);
        var hits = await services.GetRequiredService<IDocStore>().SearchAsync(new SearchQuery(vector, query, docType, componentId, topK, mode), ct);

        foreach (var hit in hits)
        {
            var page = hit.Chunk.Page is { } p ? $" p.{p}" : "";
            var component = hit.Chunk.ComponentId is { } c ? $" [{c}]" : "";
            Console.WriteLine($"{hit.Score:F3}  {hit.Chunk.Source}{page}{component} ({hit.Chunk.DocType})");
            Console.WriteLine("       " + Preview(hit.Chunk.Text));
        }
        if (hits.Count == 0) Console.WriteLine("no hits");
        return 0;
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string Preview(string text)
    {
        var oneLine = text.ReplaceLineEndings(" ");
        return oneLine.Length <= 200 ? oneLine : oneLine[..200] + "…";
    }
}
