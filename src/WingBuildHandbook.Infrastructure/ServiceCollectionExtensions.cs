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
using WingBuildHandbook.Embeddings.Ollama;
using WingBuildHandbook.Embeddings.Vertex;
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

    /// <summary>Name of the <see cref="IHttpClientFactory"/> client used for Ollama embedding calls.</summary>
    public const string OllamaHttpClient = "ollama";

    public static IServiceCollection AddWingBuildHandbook(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(config.GetSection("Gcp").Get<VertexOptions>() ?? new VertexOptions());
        services.AddSingleton(config.GetSection("Ollama").Get<OllamaOptions>() ?? new OllamaOptions());
        services.AddSingleton(config.GetSection("Embeddings").Get<EmbeddingOptions>() ?? new EmbeddingOptions());
        // A Qdrant collection holds one vector size, so the active embedding provider decides the size, and for Ollama the collection
        // too: switching providers switches collections and neither needs a re-ingest when switching back.
        services.AddSingleton(sp =>
        {
            var qdrant = config.GetSection("Qdrant").Get<QdrantOptions>() ?? new QdrantOptions();
            switch (sp.GetRequiredService<EmbeddingOptions>().Resolve())
            {
                case EmbeddingOptions.Ollama:
                    var ollama = sp.GetRequiredService<OllamaOptions>();
                    qdrant.VectorSize = ollama.Dimensions;
                    qdrant.Collection = ollama.Collection;
                    break;
                default:
                    qdrant.VectorSize = sp.GetRequiredService<VertexOptions>().OutputDimensionality;
                    break;
            }
            return qdrant;
        });
        services.AddSingleton(sp =>
        {
            var collection = sp.GetRequiredService<QdrantOptions>().Collection;
            if (sp.GetRequiredService<EmbeddingOptions>().Resolve() == EmbeddingOptions.Ollama)
            {
                var ollama = sp.GetRequiredService<OllamaOptions>();
                return new EmbeddingInfo(EmbeddingOptions.Ollama, ollama.EmbeddingModel, ollama.Dimensions, ollama.Endpoint, collection);
            }
            var vertex = sp.GetRequiredService<VertexOptions>();
            return new EmbeddingInfo(EmbeddingOptions.Vertex, vertex.EmbeddingModel, vertex.OutputDimensionality, vertex.Location, collection);
        });
        services.AddSingleton(config.GetSection("Claude").Get<ClaudeOptions>() ?? new ClaudeOptions());
        services.AddSingleton(config.GetSection("Bedrock").Get<BedrockOptions>() ?? new BedrockOptions());
        services.AddSingleton(config.GetSection("Foundry").Get<FoundryOptions>() ?? new FoundryOptions());
        services.AddSingleton(new DataLayout(ResolveDataRoot(config["Data:Root"] ?? "data")));

        services.AddHttpClient(VertexHttpClient);
        services.AddHttpClient(OllamaHttpClient);
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
        {
            var factory = sp.GetRequiredService<IHttpClientFactory>();
            // Search queries are remembered on disk; the key names the provider, model and size, so a change starts a new cache.
            var cacheDir = Path.Combine(sp.GetRequiredService<DataLayout>().CacheDir, "embeddings");
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("WingBuildHandbook.Embeddings")
                .LogInformation("Embeddings: {Embeddings}", sp.GetRequiredService<EmbeddingInfo>());

            if (sp.GetRequiredService<EmbeddingOptions>().Resolve() == EmbeddingOptions.Ollama)
            {
                var ollama = sp.GetRequiredService<OllamaOptions>();
                return new QueryEmbeddingCache(new OllamaEmbeddingGenerator(() => factory.CreateClient(OllamaHttpClient), ollama),
                    cacheDir, $"ollama|{ollama.EmbeddingModel}|{ollama.Dimensions}");
            }

            var vertex = sp.GetRequiredService<VertexOptions>();
            var generator = new VertexEmbeddingGenerator(() => factory.CreateClient(VertexHttpClient), vertex, GoogleAccessToken.FromAdc(),
                logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<VertexEmbeddingGenerator>());
            return new QueryEmbeddingCache(generator, cacheDir, $"vertex|{vertex.EmbeddingModel}|{vertex.OutputDimensionality}");
        });
        services.AddSingleton<IDocStore>(sp => new QdrantDocStore(sp.GetRequiredService<QdrantOptions>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<QdrantDocStore>()));
        services.AddSingleton(new TextChunker());

        // Claude is created on first use so md-only ingest and search work without Claude credentials.
        services.AddSingleton(sp => new Lazy<AnthropicClient>(() => ClaudeClientFactory.Create(
            sp.GetRequiredService<ClaudeOptions>(), sp.GetRequiredService<VertexOptions>().ProjectId, config[ClaudeClientFactory.ConfigurationKey],
            sp.GetRequiredService<BedrockOptions>(), sp.GetRequiredService<FoundryOptions>()),
            LazyThreadSafetyMode.PublicationOnly));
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
