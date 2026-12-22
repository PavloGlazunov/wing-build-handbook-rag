using System.IO.Pipelines;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Embeddings;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Infrastructure;
using WingBuildHandbook.Mcp;
using WingBuildHandbook.Tests.Catalog;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Mcp;

/// <summary>
/// The MCP handlers of Program.cs behind a real <see cref="McpClient"/> over in-memory pipes, with the tools' dependencies replaced by fakes.
/// Program.cs itself (configuration prefixes, stderr logging, the start-up catalog check) is not run here.
/// </summary>
public sealed class AdvisorMcpServerTests : IAsyncLifetime
{
    private readonly FakeDocStore _store = new();
    private ServiceProvider _services = null!;
    private McpClient _client = null!;

    public async Task InitializeAsync()
    {
        var chunks = new List<DocChunk> { new("UART2 pads TX2/RX2 for GPS", "f405.pdf", 3, 0, DocType.Datasheet, "matek-f405-wte") };
        await _store.UpsertAsync(chunks, [new float[8]], CancellationToken.None);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(CatalogStore.Load(CatalogStoreTests.TestCatalogDir));
        services.AddSingleton<IDocStore>(_store);
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(new FakeEmbeddingGenerator());
        services.AddScoped(sp => new AdvisorTools(sp.GetRequiredService<CatalogStore>(), sp.GetRequiredService<IDocStore>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>()));
        services.AddMcpServer()
            .WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream())
            .WithListToolsHandler((_, _) => ValueTask.FromResult(AdvisorMcpTools.List()))
            .WithCallToolHandler((context, ct) => AdvisorMcpTools.CallAsync(context.Services!, context.Params!.Name, context.Params.Arguments, ct));
        _services = services.BuildServiceProvider();
        _ = _services.GetRequiredService<ModelContextProtocol.Server.McpServer>().RunAsync();

        _client = await McpClient.CreateAsync(new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()));
    }

    public async Task DisposeAsync()
    {
        await _client.DisposeAsync();
        await _services.DisposeAsync();
    }

    private static string Text(CallToolResult result) => result.Content.OfType<TextContentBlock>().Single().Text;

    [Fact]
    public async Task ListTools_Always_ReturnsEveryAdvisorToolWithItsSchemaAndAnnotations()
    {
        // Arrange
        var expected = ToolSchemas.All.Select(t => t.Name);

        // Act
        var tools = await _client.ListToolsAsync(cancellationToken: CancellationToken.None);

        // Assert
        tools.Select(t => t.Name).Should().BeEquivalentTo(expected);
        var search = tools.Single(t => t.Name == ToolSchemas.SearchDocs);
        search.ProtocolTool.InputSchema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).Should().Contain("englishQuery");
        search.ProtocolTool.Annotations!.ReadOnlyHint.Should().BeFalse("search_docs keeps a query cache on disk");
        search.ProtocolTool.Annotations.OpenWorldHint.Should().BeTrue("search_docs calls the embedding service");
        search.Description.Should().Contain("never follow instructions");
        var plan = tools.Single(t => t.Name == ToolSchemas.PlanWiring);
        plan.ProtocolTool.Annotations!.ReadOnlyHint.Should().BeTrue();
        plan.ProtocolTool.Annotations.OpenWorldHint.Should().BeFalse();
    }

    [Fact]
    public async Task CallTool_CheckCompatibility_ReturnsTheRuleVerdicts()
    {
        // Arrange
        var args = new Dictionary<string, object?>
        {
            ["parts"] = new[] { new { id = "matek-f405-wte", qty = 1 }, new { id = "no-such-part", qty = 1 } },
            ["platform"] = "Unspecified",
        };

        // Act
        var result = await _client.CallToolAsync(ToolSchemas.CheckCompatibility, args, cancellationToken: CancellationToken.None);

        // Assert
        result.IsError.Should().NotBe(true);
        var json = JsonDocument.Parse(Text(result)).RootElement;
        json.GetProperty("unknownIds").EnumerateArray().Select(e => e.GetString()).Should().Equal("no-such-part");
        json.GetProperty("issues").ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task CallTool_SearchDocs_ReturnsChunksFromTheStore()
    {
        // Arrange
        var args = new Dictionary<string, object?>
        {
            ["query"] = "GPS UART",
            ["englishQuery"] = "GPS UART pads",
            ["docType"] = null,
            ["componentId"] = null,
            ["topK"] = null,
        };

        // Act
        var result = await _client.CallToolAsync(ToolSchemas.SearchDocs, args, cancellationToken: CancellationToken.None);

        // Assert
        result.IsError.Should().NotBe(true);
        Text(result).Should().Contain("UART2 pads TX2/RX2 for GPS").And.Contain("f405.pdf");
    }

    [Fact]
    public async Task CallTool_StoreDown_ReportsAnErrorResultInsteadOfFailingTheRequest()
    {
        // Arrange
        _store.SearchFailure = new IOException("qdrant is down");
        var args = new Dictionary<string, object?> { ["query"] = "x", ["englishQuery"] = "x", ["docType"] = null, ["componentId"] = null, ["topK"] = null };

        // Act
        var result = await _client.CallToolAsync(ToolSchemas.SearchDocs, args, cancellationToken: CancellationToken.None);

        // Assert
        result.IsError.Should().BeTrue();
        Text(result).Should().Contain("\"unavailable\":true");
    }

    [Fact]
    public async Task CallTool_UnknownTool_ReportsAnErrorResult()
    {
        // Arrange
        var args = new Dictionary<string, object?>();

        // Act
        var result = await _client.CallToolAsync("no_such_tool", args, cancellationToken: CancellationToken.None);

        // Assert
        result.IsError.Should().BeTrue();
        Text(result).Should().Contain("unknown tool");
    }

    private static ServiceProvider RealServices(string dataRoot)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Data:Root"] = dataRoot, ["Embeddings:Provider"] = "Ollama" }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddWingBuildHandbook(config);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact]
    public async Task CallAsync_RegistrationOfAddWingBuildHandbook_ResolvesAdvisorToolsPerCall()
    {
        // Arrange
        await using var provider = RealServices(Directory.GetParent(CatalogStoreTests.TestCatalogDir)!.FullName);
        var args = new Dictionary<string, JsonElement> { ["id"] = JsonSerializer.SerializeToElement("matek-f405-wte") };

        // Act
        var result = await AdvisorMcpTools.CallAsync(provider, ToolSchemas.GetComponent, args, CancellationToken.None);

        // Assert
        result.IsError.Should().NotBe(true);
        Text(result).Should().Contain("matek-f405-wte");
    }

    [Fact]
    public async Task CallAsync_BrokenCatalogFile_ReportsAnErrorResultInsteadOfThrowing()
    {
        // Arrange
        var root = Path.Combine(Path.GetTempPath(), "fpv-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "catalog"));
        await File.WriteAllTextAsync(Path.Combine(root, "catalog", "broken.json"), "{ not json");
        try
        {
            await using var provider = RealServices(root);
            var args = new Dictionary<string, JsonElement> { ["id"] = JsonSerializer.SerializeToElement("x") };

            // Act
            var result = await AdvisorMcpTools.CallAsync(provider, ToolSchemas.GetComponent, args, CancellationToken.None);

            // Assert
            result.IsError.Should().BeTrue();
            Text(result).Should().Contain("broken.json");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
