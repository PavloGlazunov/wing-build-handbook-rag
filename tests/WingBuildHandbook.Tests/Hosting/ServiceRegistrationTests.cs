using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Infrastructure;
using WingBuildHandbook.Infrastructure.Claude;
using WingBuildHandbook.Infrastructure.Embeddings;
using WingBuildHandbook.Infrastructure.VectorStore;

namespace WingBuildHandbook.Tests.Hosting;

public class ServiceRegistrationTests
{
    private static ServiceProvider Build(Dictionary<string, string?>? settings = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings ?? new() { ["Data:Root"] = Path.GetTempPath(), ["Gcp:ProjectId"] = "test-project" }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddWingBuildHandbook(config);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });
    }

    [Fact]
    public void AddWingBuildHandbook_ConfigurationValues_BindsOptions()
    {
        // Arrange
        using var provider = Build(new()
        {
            ["Data:Root"] = Path.GetTempPath(),
            ["Gcp:ProjectId"] = "test-project",
            ["Claude:Model"] = "test-model",
            ["Qdrant:Collection"] = "test-collection",
        });

        // Act
        var claude = provider.GetRequiredService<ClaudeOptions>();
        var qdrant = provider.GetRequiredService<QdrantOptions>();

        // Assert
        claude.Model.Should().Be("test-model");
        qdrant.Collection.Should().Be("test-collection");
    }

    [Fact]
    public void AddWingBuildHandbook_ClaudeBedrockAndFoundrySections_ChoosesAndConfiguresClaudeHosting()
    {
        // Arrange
        using var provider = Build(new()
        {
            ["Data:Root"] = Path.GetTempPath(),
            ["Embeddings:Provider"] = "Ollama",
            ["Claude:Provider"] = "bedrock",
            ["Bedrock:Region"] = "eu-west-1",
            ["Foundry:Resource"] = "my-resource",
        });

        // Act
        var claude = provider.GetRequiredService<ClaudeOptions>();
        var bedrock = provider.GetRequiredService<BedrockOptions>();
        var foundry = provider.GetRequiredService<FoundryOptions>();
        var client = provider.GetRequiredService<Lazy<Anthropic.AnthropicClient>>();

        // Assert
        claude.Provider.Should().Be(ClaudeProvider.Bedrock);
        bedrock.Region.Should().Be("eu-west-1");
        foundry.Resource.Should().Be("my-resource");
        client.IsValueCreated.Should().BeFalse();
    }

    [Fact]
    public void AddWingBuildHandbook_VertexProvider_ResolvesEmbeddingGeneratorWithFactoryHttpClient()
    {
        // Arrange
        using var provider = Build();

        // Act
        var httpClient = provider.GetRequiredService<IHttpClientFactory>().CreateClient(ServiceCollectionExtensions.VertexHttpClient);
        var generator = provider.GetRequiredService<Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>>();

        // Assert
        httpClient.Should().NotBeNull();
        generator.Should().NotBeNull();
    }

    [Fact]
    public void AddWingBuildHandbook_DefaultProvider_UsesVertexAndSizesQdrantFromItsDimensions()
    {
        // Arrange
        using var provider = Build();

        // Act
        var qdrant = provider.GetRequiredService<QdrantOptions>();

        // Assert
        qdrant.Collection.Should().Be("fpv_docs_v2");
        qdrant.VectorSize.Should().Be(768);
    }

    [Fact]
    public void AddWingBuildHandbook_OllamaProviderWithoutGcpProject_ResolvesWithOwnCollectionAndSize()
    {
        // Arrange
        using var provider = Build(new() { ["Data:Root"] = Path.GetTempPath(), ["Embeddings:Provider"] = "ollama" });

        // Act
        var generator = provider.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
        var pipeline = provider.GetRequiredService<IngestPipeline>();
        var qdrant = provider.GetRequiredService<QdrantOptions>();

        // Assert
        generator.Should().NotBeNull();
        pipeline.Should().NotBeNull();
        qdrant.Collection.Should().Be("fpv_docs_bge_m3");
        qdrant.VectorSize.Should().Be(1024);
    }

    [Fact]
    public void AddWingBuildHandbook_OllamaSectionOverrides_TakesCollectionAndDimensionsFromOllamaSection()
    {
        // Arrange
        using var provider = Build(new()
        {
            ["Data:Root"] = Path.GetTempPath(),
            ["Embeddings:Provider"] = "Ollama",
            ["Ollama:Dimensions"] = "768",
            ["Ollama:Collection"] = "my_collection",
        });

        // Act
        var qdrant = provider.GetRequiredService<QdrantOptions>();

        // Assert
        qdrant.Collection.Should().Be("my_collection");
        qdrant.VectorSize.Should().Be(768);
    }

    [Fact]
    public void ToString_VertexAndOllamaProviders_NamesProviderModelSizeTargetAndCollection()
    {
        // Arrange
        using var vertex = Build();
        using var ollama = Build(new() { ["Data:Root"] = Path.GetTempPath(), ["Embeddings:Provider"] = "Ollama" });

        // Act
        var vertexInfo = vertex.GetRequiredService<EmbeddingInfo>().ToString();
        var ollamaInfo = ollama.GetRequiredService<EmbeddingInfo>().ToString();

        // Assert
        vertexInfo.Should().Be("Vertex gemini-embedding-001, 768 dims, us-central1, collection fpv_docs_v2");
        ollamaInfo.Should().Be("Ollama bge-m3, 1024 dims, http://localhost:11434, collection fpv_docs_bge_m3");
    }

    [Fact]
    public void AddWingBuildHandbook_UnknownEmbeddingProvider_ThrowsAdvisorConfigurationException()
    {
        // Arrange
        using var provider = Build(new() { ["Data:Root"] = Path.GetTempPath(), ["Embeddings:Provider"] = "openai" });

        // Act
        var act = () => provider.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();

        // Assert
        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Embeddings:Provider*openai*Vertex*Ollama*");
    }

    [Fact]
    public void ResolveDataRoot_RelativePath_ResolvesAgainstCurrentDirectoryAndItsParents()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var data = Directory.CreateDirectory(Path.Combine(root.FullName, "data"));
            var nested = Directory.CreateDirectory(Path.Combine(root.FullName, "a", "b"));
            var previous = Directory.GetCurrentDirectory();
            Directory.SetCurrentDirectory(nested.FullName);
            try
            {
                // Act
                var resolved = ServiceCollectionExtensions.ResolveDataRoot("data");

                // Assert
                resolved.Should().Be(data.FullName);
            }
            finally { Directory.SetCurrentDirectory(previous); }
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void AddWingBuildHandbook_TwoScopes_GivesEachItsOwnAdvisorToolsAndSharesCatalog()
    {
        // Arrange
        using var provider = Build();

        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        // Act
        var firstTools = first.ServiceProvider.GetRequiredService<AdvisorTools>();
        var secondTools = second.ServiceProvider.GetRequiredService<AdvisorTools>();

        // Assert
        firstTools.Should().NotBeSameAs(secondTools);
        firstTools.Should().BeSameAs(first.ServiceProvider.GetRequiredService<AdvisorTools>());
        first.ServiceProvider.GetRequiredService<CatalogStore>().Should().BeSameAs(second.ServiceProvider.GetRequiredService<CatalogStore>());
    }

    [Fact]
    public void AddWingBuildHandbook_NoAnthropicKey_ResolvesPipelines()
    {
        // Arrange
        using var provider = Build();

        // Act
        var pipeline = provider.GetRequiredService<IngestPipeline>();
        var client = provider.GetRequiredService<Lazy<Anthropic.AnthropicClient>>();

        // Assert
        pipeline.Should().NotBeNull();
        client.IsValueCreated.Should().BeFalse();
    }
}
