using Anthropic;
using FpvBuildAdvisor.Core.Agent;
using FpvBuildAdvisor.Core.Catalog;
using FpvBuildAdvisor.Core.Claude;
using FpvBuildAdvisor.Core.Embeddings;
using FpvBuildAdvisor.Core.Ingest;
using FpvBuildAdvisor.Core.VectorStore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FpvBuildAdvisor.Cli;

/// <summary>Wires configuration (appsettings.json, user secrets, environment) into the Core services.</summary>
public static class Composition
{
    public static IServiceProvider Build(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
        builder.Logging.SetMinimumLevel(LogLevel.Information);

        // appsettings.json ships next to the executable, not in the current directory; user secrets must load
        // regardless of environment (the default host only adds them in Development).
        builder.Configuration.Sources.Clear();
        builder.Configuration
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true)
            .AddUserSecrets<Program>(optional: true)
            .AddEnvironmentVariables()
            .AddCommandLine(args.Where(a => a.StartsWith("--Data") || a.StartsWith("--Gcp") || a.StartsWith("--Qdrant") || a.StartsWith("--Claude")).ToArray());

        var config = builder.Configuration;
        var services = builder.Services;

        services.AddSingleton(config.GetSection("Gcp").Get<VertexOptions>() ?? new VertexOptions());
        services.AddSingleton(config.GetSection("Qdrant").Get<QdrantOptions>() ?? new QdrantOptions());
        services.AddSingleton(config.GetSection("Claude").Get<ClaudeOptions>() ?? new ClaudeOptions());
        services.AddSingleton(new DataLayout(ResolveDataRoot(config["Data:Root"] ?? "data")));

        services.AddSingleton<HttpClient>();
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
            new VertexEmbeddingGenerator(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<VertexOptions>(), GoogleAccessToken.FromAdc()));
        services.AddSingleton<IDocStore>(sp => new QdrantDocStore(sp.GetRequiredService<QdrantOptions>()));
        services.AddSingleton(new TextChunker());

        // Claude is created on first use so md-only ingest and search work without an API key.
        services.AddSingleton(new Lazy<AnthropicClient>(() => ClaudeClientFactory.Create(config[ClaudeClientFactory.ConfigurationKey])));
        services.AddSingleton(sp =>
        {
            var client = sp.GetRequiredService<Lazy<AnthropicClient>>();
            var options = sp.GetRequiredService<ClaudeOptions>();
            return new DiagramDescriber(sp.GetRequiredService<DataLayout>().CacheDir,
                (png, ct) => DiagramDescriber.ClaudeDescriber(client.Value, options)(png, ct));
        });
        services.AddSingleton<ISpecExtractor>(sp =>
        {
            var client = sp.GetRequiredService<Lazy<AnthropicClient>>();
            var options = sp.GetRequiredService<ClaudeOptions>();
            return new SpecExtractor((system, user, schema, ct) => SpecExtractor.ClaudeCompleter(client.Value, options)(system, user, schema, ct));
        });
        services.AddSingleton<IPinoutExtractor>(sp =>
        {
            var client = sp.GetRequiredService<Lazy<AnthropicClient>>();
            var options = sp.GetRequiredService<ClaudeOptions>();
            return new PinoutExtractor((system, user, ct) => PinoutExtractor.ClaudeCompleter(client.Value, options)(system, user, ct));
        });
        services.AddSingleton(sp => new PinoutPipeline(
            sp.GetRequiredService<DataLayout>(),
            sp.GetRequiredService<DiagramDescriber>(),
            sp.GetRequiredService<IPinoutExtractor>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<PinoutPipeline>()));
        services.AddSingleton(sp => CatalogStore.Load(sp.GetRequiredService<DataLayout>().CatalogDir));
        services.AddSingleton(sp => new AdvisorTools(
            sp.GetRequiredService<CatalogStore>(),
            sp.GetRequiredService<IDocStore>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>()));
        services.AddSingleton(sp => new IngestPipeline(
            sp.GetRequiredService<DataLayout>(),
            sp.GetRequiredService<TextChunker>(),
            sp.GetRequiredService<DiagramDescriber>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            sp.GetRequiredService<IDocStore>(),
            sp.GetService<ISpecExtractor>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<IngestPipeline>()));

        return builder.Build().Services;
    }

    /// <summary>
    /// A relative Data:Root is resolved against the current directory, then against each parent, so
    /// `dotnet run --project src/FpvBuildAdvisor.Cli` from the repo root and running the built exe both find `data/`.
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
