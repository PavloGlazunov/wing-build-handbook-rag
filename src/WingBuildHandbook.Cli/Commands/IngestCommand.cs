using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Infrastructure.Embeddings;

namespace WingBuildHandbook.Cli.Commands;

public static class IngestCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken ct)
    {
        var layout = services.GetRequiredService<DataLayout>();
        var options = new IngestOptions(layout.Root, ForceCatalog: args.Contains("--force-catalog"), VisionAll: args.Contains("--vision-all"),
            ForceEmbed: args.Contains("--force-embed"),
            Chunking: Option(args, "--chunking") switch
            {
                null or "structural" => ChunkingStrategy.Structural,
                "semantic" => ChunkingStrategy.Semantic,
                "small-to-big" => ChunkingStrategy.SmallToBig,
                var other => throw new ArgumentException($"--chunking must be structural, semantic or small-to-big, not '{other}'"),
            },
            SemanticPercentile: double.TryParse(Option(args, "--semantic-percentile"), System.Globalization.CultureInfo.InvariantCulture, out var percentile) ? percentile : 90,
            ChildChars: int.TryParse(Option(args, "--child-chars"), out var childChars) ? childChars : 800,
            Tables: args.Contains("--tables"));

        var embeddings = services.GetRequiredService<EmbeddingInfo>();
        Console.WriteLine($"Ingesting from {layout.Root} ...");
        Console.WriteLine($"embeddings: {embeddings}");
        Console.WriteLine($"chunking:   {options.Chunking}{(options.Chunking == ChunkingStrategy.Semantic ? $" (percentile {options.SemanticPercentile})" : options.Chunking == ChunkingStrategy.SmallToBig ? $" (children of {options.ChildChars} chars)" : "")}");
        if (options.Tables) Console.WriteLine("tables:     ruled PDF tables read as markdown");
        var summary = await services.GetRequiredService<IngestPipeline>().RunAsync(options, ct);

        Console.WriteLine($"embeddings: {embeddings}");
        Console.WriteLine($"documents: {summary.Documents}");
        Console.WriteLine($"chunks:    {summary.Chunks}");
        Console.WriteLine($"unchanged: {summary.Unchanged} document(s), not embedded again");
        Console.WriteLine($"vision:    {summary.VisionPages} pages");
        Console.WriteLine($"catalog:   {summary.CatalogWritten} files written");
        if (summary.Failed > 0) Console.WriteLine($"FAILED:    {summary.Failed} document(s), see log above");
        return summary.Failed > 0 ? 1 : 0;
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
