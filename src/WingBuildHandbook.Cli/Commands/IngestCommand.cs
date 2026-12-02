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
            ForceEmbed: args.Contains("--force-embed"));

        var embeddings = services.GetRequiredService<EmbeddingInfo>();
        Console.WriteLine($"Ingesting from {layout.Root} ...");
        Console.WriteLine($"embeddings: {embeddings}");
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
}
