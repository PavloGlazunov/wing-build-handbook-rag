using Anthropic;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Infrastructure.Claude;
using WingBuildHandbook.Infrastructure.Embeddings;
using WingBuildHandbook.Infrastructure.VectorStore;

namespace WingBuildHandbook.Infrastructure;

/// <summary>
/// The one place that turns configuration into Core and Infrastructure services, shared by the CLI and the web app. Everything is a
/// singleton except <see cref="AdvisorTools"/>, which keeps per-conversation state (retrieved sources) and is scoped:
/// the CLI uses one scope for its run, the web app one per browser circuit.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Name of the <see cref="IHttpClientFactory"/> client used for Vertex embedding calls.</summary>
    public const string VertexHttpClient = "vertex";

    public static IServiceCollection AddWingBuildHandbook(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(config.GetSection("Gcp").Get<VertexOptions>() ?? new VertexOptions());
        services.AddSingleton(config.GetSection("Qdrant").Get<QdrantOptions>() ?? new QdrantOptions());
        services.AddSingleton(config.GetSection("Claude").Get<ClaudeOptions>() ?? new ClaudeOptions());
        services.AddSingleton(new DataLayout(ResolveDataRoot(config["Data:Root"] ?? "data")));

        services.AddHttpClient(VertexHttpClient);
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
        {
            var factory = sp.GetRequiredService<IHttpClientFactory>();
            var vertex = sp.GetRequiredService<VertexOptions>();
            var generator = new VertexEmbeddingGenerator(() => factory.CreateClient(VertexHttpClient), vertex, GoogleAccessToken.FromAdc(),
                logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<VertexEmbeddingGenerator>());
            // Search queries are remembered on disk; the key names the model, so a changed model starts a new cache.
            return new QueryEmbeddingCache(generator, Path.Combine(sp.GetRequiredService<DataLayout>().CacheDir, "embeddings"),
                $"vertex|{vertex.EmbeddingModel}|{vertex.OutputDimensionality}");
        });
        services.AddSingleton<IDocStore>(sp => new QdrantDocStore(sp.GetRequiredService<QdrantOptions>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<QdrantDocStore>()));
        services.AddSingleton(new TextChunker());

        // Claude is created on first use so md-only ingest and search work without Claude credentials.
        services.AddSingleton(sp => new Lazy<AnthropicClient>(() => ClaudeClientFactory.Create(
            sp.GetRequiredService<ClaudeOptions>(), sp.GetRequiredService<VertexOptions>().ProjectId, config[ClaudeClientFactory.ConfigurationKey])));
        services.AddSingleton(sp =>
        {
            var client = sp.GetRequiredService<Lazy<AnthropicClient>>();
            var options = sp.GetRequiredService<ClaudeOptions>();
            return new DiagramDescriber(sp.GetRequiredService<DataLayout>().CacheDir,
                (png, ct) => ClaudeCompleters.Diagram(client.Value, options)(png, ct));
        });
        services.AddSingleton(sp =>
        {
            var client = sp.GetRequiredService<Lazy<AnthropicClient>>();
            var options = sp.GetRequiredService<ClaudeOptions>();
            return new SpecExtractor((system, user, schema, ct) => ClaudeCompleters.Spec(client.Value, options)(system, user, schema, ct));
        });
        services.AddSingleton<ISpecExtractor>(sp => sp.GetRequiredService<SpecExtractor>());
        services.AddSingleton(sp => new UploadedDatasheetReader(sp.GetRequiredService<SpecExtractor>(), sp.GetRequiredService<DiagramDescriber>()));
        services.AddSingleton<IPinoutExtractor>(sp =>
        {
            var client = sp.GetRequiredService<Lazy<AnthropicClient>>();
            var options = sp.GetRequiredService<ClaudeOptions>();
            return new PinoutExtractor((system, user, ct) => ClaudeCompleters.Pinout(client.Value, options)(system, user, ct));
        });
        services.AddSingleton(sp => new PinoutPipeline(
            sp.GetRequiredService<DataLayout>(),
            sp.GetRequiredService<DiagramDescriber>(),
            sp.GetRequiredService<IPinoutExtractor>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<PinoutPipeline>()));
        services.AddSingleton(sp => CatalogStore.Load(sp.GetRequiredService<DataLayout>().CatalogDir));
        services.AddScoped(sp => new AdvisorTools(
            sp.GetRequiredService<CatalogStore>(),
            sp.GetRequiredService<IDocStore>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<AdvisorTools>()));
        services.AddSingleton(sp => new IngestPipeline(
            sp.GetRequiredService<DataLayout>(),
            sp.GetRequiredService<TextChunker>(),
            sp.GetRequiredService<DiagramDescriber>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            sp.GetRequiredService<IDocStore>(),
            sp.GetService<ISpecExtractor>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<IngestPipeline>()));

        return services;
    }

    /// <summary>
    /// A relative Data:Root is resolved against the current directory, then against each parent, so
    /// `dotnet run --project src/WingBuildHandbook.Cli` from the repo root and running the built exe both find `data/`.
    /// </summary>
    public static string ResolveDataRoot(string configured)
    {
        if (Path.IsPathRooted(configured)) return configured;

        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, configured);
            if (Directory.Exists(candidate)) return candidate;
        }
        return Path.GetFullPath(configured);
    }
}
