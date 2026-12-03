using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Core;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.Usage;
using WingBuildHandbook.Domain.Catalog;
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
    public void Options_are_bound_from_configuration()
    {
        using var provider = Build(new()
        {
            ["Data:Root"] = Path.GetTempPath(),
            ["Gcp:ProjectId"] = "test-project",
            ["Claude:Model"] = "test-model",
            ["Qdrant:Collection"] = "test-collection",
        });

        provider.GetRequiredService<ClaudeOptions>().Model.Should().Be("test-model");
        provider.GetRequiredService<QdrantOptions>().Collection.Should().Be("test-collection");
    }

    [Fact]
    public void Claude_hosting_is_chosen_and_configured_from_the_claude_bedrock_and_foundry_sections()
    {
        using var provider = Build(new()
        {
            ["Data:Root"] = Path.GetTempPath(),
            ["Embeddings:Provider"] = "Ollama",
            ["Claude:Provider"] = "bedrock",
            ["Bedrock:Region"] = "eu-west-1",
            ["Foundry:Resource"] = "my-resource",
        });

        provider.GetRequiredService<ClaudeOptions>().Provider.Should().Be(ClaudeProvider.Bedrock);
        provider.GetRequiredService<BedrockOptions>().Region.Should().Be("eu-west-1");
        provider.GetRequiredService<FoundryOptions>().Resource.Should().Be("my-resource");
        provider.GetRequiredService<Lazy<Anthropic.AnthropicClient>>().IsValueCreated.Should().BeFalse();
    }

    [Fact]
    public void Vertex_embedding_generator_resolves_with_a_factory_http_client()
    {
        using var provider = Build();

        provider.GetRequiredService<IHttpClientFactory>().CreateClient(ServiceCollectionExtensions.VertexHttpClient).Should().NotBeNull();
        provider.GetRequiredService<Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>>().Should().NotBeNull();
    }

    [Fact]
    public void Vertex_is_the_default_provider_and_sizes_qdrant_from_its_dimensions()
    {
        using var provider = Build();

        var qdrant = provider.GetRequiredService<QdrantOptions>();
        qdrant.Collection.Should().Be("fpv_docs_v2");
        qdrant.VectorSize.Should().Be(768);
    }

    [Fact]
    public void Ollama_provider_resolves_without_a_gcp_project_and_uses_its_own_collection_and_size()
    {
        using var provider = Build(new() { ["Data:Root"] = Path.GetTempPath(), ["Embeddings:Provider"] = "ollama" });

        provider.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>().Should().NotBeNull();
        provider.GetRequiredService<IngestPipeline>().Should().NotBeNull();
        var qdrant = provider.GetRequiredService<QdrantOptions>();
        qdrant.Collection.Should().Be("fpv_docs_bge_m3");
        qdrant.VectorSize.Should().Be(1024);
    }

    [Fact]
    public void Ollama_collection_and_dimensions_come_from_the_ollama_section()
    {
        using var provider = Build(new()
        {
            ["Data:Root"] = Path.GetTempPath(),
            ["Embeddings:Provider"] = "Ollama",
            ["Ollama:Dimensions"] = "768",
            ["Ollama:Collection"] = "my_collection",
        });

        var qdrant = provider.GetRequiredService<QdrantOptions>();
        qdrant.Collection.Should().Be("my_collection");
        qdrant.VectorSize.Should().Be(768);
    }

    [Fact]
    public void Embedding_info_names_the_active_provider_model_size_target_and_collection()
    {
        using var vertex = Build();
        using var ollama = Build(new() { ["Data:Root"] = Path.GetTempPath(), ["Embeddings:Provider"] = "Ollama" });

        vertex.GetRequiredService<EmbeddingInfo>().ToString().Should()
            .Be("Vertex gemini-embedding-001, 768 dims, us-central1, collection fpv_docs_v2");
        ollama.GetRequiredService<EmbeddingInfo>().ToString().Should()
            .Be("Ollama bge-m3, 1024 dims, http://localhost:11434, collection fpv_docs_bge_m3");
    }

    [Fact]
    public void Unknown_embedding_provider_is_a_configuration_error()
    {
        using var provider = Build(new() { ["Data:Root"] = Path.GetTempPath(), ["Embeddings:Provider"] = "openai" });

        var act = () => provider.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();

        act.Should().Throw<AdvisorConfigurationException>().WithMessage("*Embeddings:Provider*openai*Vertex*Ollama*");
    }

    [Fact]
    public void Relative_data_root_is_resolved_against_the_current_directory_and_its_parents()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var data = Directory.CreateDirectory(Path.Combine(root.FullName, "data"));
            var nested = Directory.CreateDirectory(Path.Combine(root.FullName, "a", "b"));
            var previous = Directory.GetCurrentDirectory();
            Directory.SetCurrentDirectory(nested.FullName);
            try { ServiceCollectionExtensions.ResolveDataRoot("data").Should().Be(data.FullName); }
            finally { Directory.SetCurrentDirectory(previous); }
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Each_scope_gets_its_own_advisor_tools_but_shares_the_catalog()
    {
        using var provider = Build();

        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        first.ServiceProvider.GetRequiredService<AdvisorTools>().Should().NotBeSameAs(second.ServiceProvider.GetRequiredService<AdvisorTools>());
        first.ServiceProvider.GetRequiredService<AdvisorTools>().Should().BeSameAs(first.ServiceProvider.GetRequiredService<AdvisorTools>());
        first.ServiceProvider.GetRequiredService<CatalogStore>().Should().BeSameAs(second.ServiceProvider.GetRequiredService<CatalogStore>());
    }

    [Fact]
    public void The_pipelines_can_be_resolved_without_an_anthropic_key()
    {
        using var provider = Build();

        provider.GetRequiredService<IngestPipeline>().Should().NotBeNull();
        provider.GetRequiredService<Lazy<Anthropic.AnthropicClient>>().IsValueCreated.Should().BeFalse();
    }
}
