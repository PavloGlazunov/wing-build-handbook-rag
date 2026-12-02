using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.Usage;
using WingBuildHandbook.Infrastructure;
using WingBuildHandbook.Infrastructure.Claude;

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
        provider.GetRequiredService<WingBuildHandbook.Infrastructure.VectorStore.QdrantOptions>().Collection.Should().Be("test-collection");
    }

    [Fact]
    public void Vertex_embedding_generator_resolves_with_a_factory_http_client()
    {
        using var provider = Build();

        provider.GetRequiredService<IHttpClientFactory>().CreateClient(ServiceCollectionExtensions.VertexHttpClient).Should().NotBeNull();
        provider.GetRequiredService<Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>>().Should().NotBeNull();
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
