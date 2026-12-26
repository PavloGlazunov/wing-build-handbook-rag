using Anthropic;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WingBuildHandbook.Chat.Ollama;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.Rerank;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Embeddings.Ollama;
using WingBuildHandbook.Embeddings.Vertex;
using WingBuildHandbook.Infrastructure.Claude;
using WingBuildHandbook.Infrastructure.Embeddings;
using WingBuildHandbook.Infrastructure.VectorStore;
using WingBuildHandbook.Rerank.Tei;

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

    /// <summary>Name of the <see cref="IHttpClientFactory"/> client used for the local chat model.</summary>
    public const string OllamaChatHttpClient = "ollama-chat";

    /// <summary>Name of the <see cref="IHttpClientFactory"/> client used for the local reranker.</summary>
    public const string RerankHttpClient = "rerank";

    public static IServiceCollection AddWingBuildHandbook(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(config.GetSection("Gcp").Get<VertexOptions>() ?? new VertexOptions());
        services.AddSingleton(config.GetSection("Ollama").Get<OllamaOptions>() ?? new OllamaOptions());
        services.AddSingleton(config.GetSection("Embeddings").Get<EmbeddingOptions>() ?? new EmbeddingOptions());
        // The provider is resolved once, here. A Qdrant collection holds one vector size, so the active provider decides the size, and for
        // Ollama the collection too: switching providers switches collections and neither needs a re-ingest when switching back.
        var qdrant = config.GetSection("Qdrant").Get<QdrantOptions>() ?? new QdrantOptions();
        services.AddSingleton(sp =>
        {
            if (sp.GetRequiredService<EmbeddingOptions>().Resolve() == EmbeddingOptions.Ollama)
            {
                var ollama = sp.GetRequiredService<OllamaOptions>();
                return new EmbeddingInfo(EmbeddingOptions.Ollama, ollama.EmbeddingModel, ollama.Dimensions, ollama.Endpoint, ollama.Collection);
            }
            var vertex = sp.GetRequiredService<VertexOptions>();
            return new EmbeddingInfo(EmbeddingOptions.Vertex, vertex.EmbeddingModel, vertex.OutputDimensionality, vertex.Location, qdrant.Collection);
        });
        services.AddSingleton(sp =>
        {
            var info = sp.GetRequiredService<EmbeddingInfo>();
            qdrant.VectorSize = info.Dimensions;
            qdrant.Collection = info.Collection;
            return qdrant;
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
            var info = sp.GetRequiredService<EmbeddingInfo>();
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("WingBuildHandbook.Embeddings").LogInformation("Embeddings: {Embeddings}", info);

            IEmbeddingGenerator<string, Embedding<float>> generator = info.Provider == EmbeddingOptions.Ollama
                ? new OllamaEmbeddingGenerator(() => factory.CreateClient(OllamaHttpClient), sp.GetRequiredService<OllamaOptions>())
                : new VertexEmbeddingGenerator(() => factory.CreateClient(VertexHttpClient), sp.GetRequiredService<VertexOptions>(), GoogleAccessToken.FromAdc(),
                    logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<VertexEmbeddingGenerator>());
            return new QueryEmbeddingCache(generator, cacheDir, $"{info.Provider.ToLowerInvariant()}|{info.Model}|{info.Dimensions}");
        });
        // The local chat model is only used by `chat --local` and `eval --local`; nothing here touches the network.
        services.AddSingleton(config.GetSection("OllamaChat").Get<OllamaChatOptions>() ?? new OllamaChatOptions());
        // A model on a CPU needs minutes for a long answer, so the default 100 s timeout is too tight.
        services.AddHttpClient(OllamaChatHttpClient, client => client.Timeout = TimeSpan.FromMinutes(10));
        services.AddSingleton(sp =>
        {
            var factory = sp.GetRequiredService<IHttpClientFactory>();
            return new OllamaConversationFactory(sp.GetRequiredService<OllamaChatOptions>(), () => factory.CreateClient(OllamaChatHttpClient));
        });
        // The reranker is only called where a command or tool asks for it (--rerank); nothing here touches the network.
        services.AddSingleton(config.GetSection("Rerank").Get<TeiOptions>() ?? new TeiOptions());
        // A cross-encoder on a CPU needs tens of seconds for 30 long chunks, so the default 100 s timeout is too tight.
        services.AddHttpClient(RerankHttpClient, client => client.Timeout = TimeSpan.FromMinutes(10));
        services.AddSingleton<IReranker>(sp =>
        {
            var factory = sp.GetRequiredService<IHttpClientFactory>();
            var tei = new TeiReranker(() => factory.CreateClient(RerankHttpClient), sp.GetRequiredService<TeiOptions>());
            // Scores are remembered on disk, keyed by what the server runs (model, input length): see CachedReranker.
            return new CachedReranker(tei, Path.Combine(sp.GetRequiredService<DataLayout>().CacheDir, "rerank"), tei.IdentityAsync);
        });
        services.AddSingleton<IDocStore>(sp => new QdrantDocStore(sp.GetRequiredService<QdrantOptions>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<QdrantDocStore>()));
        services.AddSingleton(new TextChunker());
        services.AddSingleton(sp => new SemanticChunker(sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>()));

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
            var options = sp.GetRequiredService<ClaudeOptions>();
            // Keyed by what answers the call: platform and model (the effort is fixed in ClaudeCompleters), so changing
            // Claude:ExtractionModel starts a new cache instead of replaying another model's answers. Spec and pinout extraction
            // share it: their prompts and schemas differ, so their keys never meet.
            return new ExtractionCache(Path.Combine(sp.GetRequiredService<DataLayout>().CacheDir, "extraction"), $"{options.Provider}|{options.ExtractionModelOrDefault}");
        });
        services.AddSingleton(sp =>
        {
            var client = sp.GetRequiredService<Lazy<AnthropicClient>>();
            var options = sp.GetRequiredService<ClaudeOptions>();
            return new SpecExtractor((system, user, schema, ct) => ClaudeCompleters.Spec(client.Value, options)(system, user, schema, ct), sp.GetRequiredService<ExtractionCache>());
        });
        services.AddSingleton(sp => new UploadedDatasheetReader(sp.GetRequiredService<SpecExtractor>(), sp.GetRequiredService<DiagramDescriber>()));
        services.AddSingleton(sp =>
        {
            var client = sp.GetRequiredService<Lazy<AnthropicClient>>();
            var options = sp.GetRequiredService<ClaudeOptions>();
            return new PinoutExtractor((system, user, ct) => ClaudeCompleters.Pinout(client.Value, options)(system, user, ct), sp.GetRequiredService<ExtractionCache>());
        });
        services.AddSingleton(sp => new PinoutPipeline(
            sp.GetRequiredService<DataLayout>(),
            sp.GetRequiredService<DiagramDescriber>(),
            sp.GetRequiredService<PinoutExtractor>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<PinoutPipeline>()));
        services.AddSingleton(sp => new PinoutReviewer(sp.GetRequiredService<DataLayout>(), sp.GetRequiredService<DiagramDescriber>()));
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
            sp.GetRequiredService<SpecExtractor>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<IngestPipeline>(),
            sp.GetRequiredService<SemanticChunker>()));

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
