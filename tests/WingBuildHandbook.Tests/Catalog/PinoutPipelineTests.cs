using System.Text.Json.Nodes;
using FluentAssertions;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Tests.Ingest;

namespace WingBuildHandbook.Tests.Catalog;

public class PinoutPipelineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fpv-pinout").FullName;
    private readonly DataLayout _layout;
    private readonly RecordingExtractor _extractor = new();

    public PinoutPipelineTests() => _layout = new DataLayout(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Stands in for the Claude call behind <see cref="PinoutExtractor"/>; reads the id, name and text back out of its user message.</summary>
    private sealed class RecordingExtractor
    {
        public List<(string Id, string Name, string Text)> Calls { get; } = [];
        public HashSet<string> FailFor { get; } = [];

        public Task<string> CompleteAsync(string system, string user, CancellationToken ct)
        {
            var lines = user.Split('\n', 3);
            var id = lines[0]["Component id: ".Length..];
            Calls.Add((id, lines[1]["Component name: ".Length..], lines[2]));
            if (FailFor.Contains(id)) throw new InvalidDataException($"bad response for {id}");
            return Task.FromResult("""{"pads":[{"label":"TX1","function":"UartTx","group":"UART1","voltageV":null,"note":""}]}""");
        }
    }

    private PinoutPipeline Pipeline() =>
        new(_layout, new DiagramDescriber(_layout.CacheDir, (_, _) => throw new InvalidOperationException("vision must not be called")),
            new PinoutExtractor(_extractor.CompleteAsync));

    private string CatalogFile(string id) => Path.Combine(_layout.CatalogDir, id + ".json");

    private void AddComponent(string id, string datasheetMd, string? catalogJson = null)
    {
        var folder = Path.Combine(_layout.DatasheetsDir, id);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "sheet.md"), datasheetMd);
        Directory.CreateDirectory(_layout.CatalogDir);
        File.WriteAllText(CatalogFile(id), catalogJson ?? $$"""{ "id": "{{id}}", "name": "Part {{id}}", "type": "Gps", "notes": "keep me" }""");
    }

    private JsonObject Catalog(string id) => JsonNode.Parse(File.ReadAllText(CatalogFile(id)))!.AsObject();

    [Fact]
    public async Task RunAsync_ExtractedPads_AddsThemToCatalogFileWithoutTouchingOtherFields()
    {
        // Arrange
        AddComponent("gps-a", "GPS pads TX RX 5V");

        // Act
        var summary = await Pipeline().RunAsync(null, force: false, CancellationToken.None);

        // Assert
        summary.Written.Should().Be(1);
        var json = Catalog("gps-a");
        json["notes"]!.GetValue<string>().Should().Be("keep me");
        json["pinout"]!["verified"]!.GetValue<bool>().Should().BeFalse();
        json["pinout"]!["pads"]![0]!["label"]!.GetValue<string>().Should().Be("TX1");
        json["pinout"]!["pads"]![0]!["function"]!.GetValue<string>().Should().Be("UartTx");
        CatalogJson.Deserialize(File.ReadAllText(CatalogFile("gps-a"))).Pinout!.Pads.Should().ContainSingle();
    }

    [Fact]
    public async Task RunAsync_CatalogComponentWithDatasheet_PassesCatalogNameAndDatasheetTextToExtractor()
    {
        // Arrange
        AddComponent("gps-a", "GPS pads TX RX 5V");

        // Act
        await Pipeline().RunAsync(null, false, CancellationToken.None);

        // Assert
        _extractor.Calls.Should().ContainSingle();
        _extractor.Calls[0].Id.Should().Be("gps-a");
        _extractor.Calls[0].Name.Should().Be("Part gps-a");
        _extractor.Calls[0].Text.Should().Contain("GPS pads TX RX 5V").And.Contain("sheet.md");
    }

    [Fact]
    public async Task RunAsync_ExistingPinoutWithoutForce_KeepsPinoutAndSkipsExtractor()
    {
        // Arrange
        AddComponent("gps-a", "text", """{ "id": "gps-a", "name": "G", "type": "Gps", "pinout": { "verified": false, "pads": [ { "label": "OLD", "function": "Other" } ] } }""");

        // Act
        var summary = await Pipeline().RunAsync(null, force: false, CancellationToken.None);

        // Assert
        summary.Skipped.Should().Be(1);
        _extractor.Calls.Should().BeEmpty();
        Catalog("gps-a")["pinout"]!["pads"]![0]!["label"]!.GetValue<string>().Should().Be("OLD");
    }

    [Fact]
    public async Task RunAsync_ForceWithUnverifiedPinout_ReplacesPinout()
    {
        // Arrange
        AddComponent("gps-a", "text", """{ "id": "gps-a", "name": "G", "type": "Gps", "pinout": { "verified": false, "pads": [ { "label": "OLD", "function": "Other" } ] } }""");

        // Act
        var summary = await Pipeline().RunAsync(null, force: true, CancellationToken.None);

        // Assert
        summary.Written.Should().Be(1);
        Catalog("gps-a")["pinout"]!["pads"]![0]!["label"]!.GetValue<string>().Should().Be("TX1");
    }

    [Fact]
    public async Task RunAsync_ForceAgainOverUnchangedDatasheet_AsksModelAgainInsteadOfReplayingCache()
    {
        // Arrange
        AddComponent("gps-a", "GPS pads TX RX 5V");
        var pipeline = new PinoutPipeline(_layout, new DiagramDescriber(_layout.CacheDir, (_, _) => throw new InvalidOperationException("vision must not be called")),
            new PinoutExtractor(_extractor.CompleteAsync, new ExtractionCache(Path.Combine(_layout.CacheDir, "extraction"), "test-model")));
        await pipeline.RunAsync(null, force: false, CancellationToken.None);

        // Act
        var summary = await pipeline.RunAsync(null, force: true, CancellationToken.None);

        // Assert
        summary.Written.Should().Be(1);
        _extractor.Calls.Should().HaveCount(2, "--force exists to retry an answer that parsed but was wrong, so it never replays the cache");
    }

    [Fact]
    public async Task RunAsync_ForceWithVerifiedPinout_NeverOverwritesIt()
    {
        // Arrange
        AddComponent("gps-a", "text", """{ "id": "gps-a", "name": "G", "type": "Gps", "pinout": { "verified": true, "pads": [ { "label": "CHECKED", "function": "Other" } ] } }""");

        // Act
        var summary = await Pipeline().RunAsync(null, force: true, CancellationToken.None);

        // Assert
        summary.Written.Should().Be(0);
        _extractor.Calls.Should().BeEmpty();
        summary.Problems.Should().ContainSingle(p => p.Contains("gps-a") && p.Contains("verified"));
        Catalog("gps-a")["pinout"]!["pads"]![0]!["label"]!.GetValue<string>().Should().Be("CHECKED");
    }

    [Fact]
    public async Task RunAsync_ComponentWithoutCatalogFile_ReportsProblemAndDoesNotExtract()
    {
        // Arrange
        var folder = Path.Combine(_layout.DatasheetsDir, "orphan");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "sheet.md"), "text");

        // Act
        var summary = await Pipeline().RunAsync(null, false, CancellationToken.None);

        // Assert
        summary.Problems.Should().ContainSingle(p => p.Contains("orphan") && p.Contains("ingest"));
        _extractor.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_RequestedComponentId_ProcessesOnlyThatComponent()
    {
        // Arrange
        AddComponent("gps-a", "a");
        AddComponent("gps-b", "b");

        // Act
        await Pipeline().RunAsync("gps-b", false, CancellationToken.None);

        // Assert
        _extractor.Calls.Select(c => c.Id).Should().Equal("gps-b");
    }

    [Fact]
    public async Task RunAsync_OneComponentFails_ContinuesWithTheOthers()
    {
        // Arrange
        AddComponent("gps-a", "a");
        AddComponent("gps-b", "b");
        _extractor.FailFor.Add("gps-a");

        // Act
        var summary = await Pipeline().RunAsync(null, false, CancellationToken.None);

        // Assert
        summary.Written.Should().Be(1);
        summary.Problems.Should().ContainSingle(p => p.Contains("gps-a"));
        Catalog("gps-b")["pinout"].Should().NotBeNull();
        Catalog("gps-a")["pinout"].Should().BeNull();
    }

    [Fact]
    public async Task RunAsync_PdfDatasheet_TakesPagesFromVisionCacheOnly()
    {
        // Arrange
        var folder = Path.Combine(_layout.DatasheetsDir, "fc-a");
        Directory.CreateDirectory(folder);
        var pdf = Path.Combine(folder, "sheet.pdf");
        File.WriteAllBytes(pdf, DocumentLoaderTests.BuildPdf("Alpha", "Beta"));
        Directory.CreateDirectory(_layout.CacheDir);
        File.WriteAllText(Path.Combine(_layout.CacheDir, DiagramDescriber.CacheKey(pdf, 2) + ".md"), "CACHED PINOUT PAGE");
        Directory.CreateDirectory(_layout.CatalogDir);
        File.WriteAllText(CatalogFile("fc-a"), """{ "id": "fc-a", "name": "FC", "type": "FlightController" }""");

        // Act
        await Pipeline().RunAsync(null, false, CancellationToken.None);

        // Assert
        var text = _extractor.Calls.Should().ContainSingle().Subject.Text;
        text.Should().Contain("CACHED PINOUT PAGE").And.Contain("page 2").And.NotContain("page 1");
    }

    [Fact]
    public async Task RunAsync_PdfWithoutCachedTranscription_ReportsProblemAskingForIngestFirst()
    {
        // Arrange
        var folder = Path.Combine(_layout.DatasheetsDir, "fc-a");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "sheet.pdf"), DocumentLoaderTests.BuildPdf("Alpha"));
        Directory.CreateDirectory(_layout.CatalogDir);
        File.WriteAllText(CatalogFile("fc-a"), """{ "id": "fc-a", "name": "FC", "type": "FlightController" }""");

        // Act
        var summary = await Pipeline().RunAsync(null, false, CancellationToken.None);

        // Assert
        summary.Problems.Should().ContainSingle(p => p.Contains("fc-a") && p.Contains("--vision-all"));
        _extractor.Calls.Should().BeEmpty();
    }
}
