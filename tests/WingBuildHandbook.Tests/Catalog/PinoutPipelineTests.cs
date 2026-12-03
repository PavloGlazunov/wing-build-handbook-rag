using System.Text.Json.Nodes;
using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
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
    public async Task Extracted_pads_are_added_to_the_catalog_file_without_touching_other_fields()
    {
        AddComponent("gps-a", "GPS pads TX RX 5V");

        var summary = await Pipeline().RunAsync(null, force: false, CancellationToken.None);

        summary.Written.Should().Be(1);
        var json = Catalog("gps-a");
        json["notes"]!.GetValue<string>().Should().Be("keep me");
        json["pinout"]!["verified"]!.GetValue<bool>().Should().BeFalse();
        json["pinout"]!["pads"]![0]!["label"]!.GetValue<string>().Should().Be("TX1");
        json["pinout"]!["pads"]![0]!["function"]!.GetValue<string>().Should().Be("UartTx");
        CatalogJson.Deserialize(File.ReadAllText(CatalogFile("gps-a"))).Pinout!.Pads.Should().ContainSingle();
    }

    [Fact]
    public async Task Extractor_receives_the_component_name_from_the_catalog_and_the_datasheet_text()
    {
        AddComponent("gps-a", "GPS pads TX RX 5V");

        await Pipeline().RunAsync(null, false, CancellationToken.None);

        _extractor.Calls.Should().ContainSingle();
        _extractor.Calls[0].Id.Should().Be("gps-a");
        _extractor.Calls[0].Name.Should().Be("Part gps-a");
        _extractor.Calls[0].Text.Should().Contain("GPS pads TX RX 5V").And.Contain("sheet.md");
    }

    [Fact]
    public async Task Existing_pinout_is_kept_and_the_extractor_is_not_called()
    {
        AddComponent("gps-a", "text", """{ "id": "gps-a", "name": "G", "type": "Gps", "pinout": { "verified": false, "pads": [ { "label": "OLD", "function": "Other" } ] } }""");

        var summary = await Pipeline().RunAsync(null, force: false, CancellationToken.None);

        summary.Skipped.Should().Be(1);
        _extractor.Calls.Should().BeEmpty();
        Catalog("gps-a")["pinout"]!["pads"]![0]!["label"]!.GetValue<string>().Should().Be("OLD");
    }

    [Fact]
    public async Task Force_replaces_an_unverified_pinout()
    {
        AddComponent("gps-a", "text", """{ "id": "gps-a", "name": "G", "type": "Gps", "pinout": { "verified": false, "pads": [ { "label": "OLD", "function": "Other" } ] } }""");

        var summary = await Pipeline().RunAsync(null, force: true, CancellationToken.None);

        summary.Written.Should().Be(1);
        Catalog("gps-a")["pinout"]!["pads"]![0]!["label"]!.GetValue<string>().Should().Be("TX1");
    }

    [Fact]
    public async Task Force_never_overwrites_a_pinout_a_person_has_verified()
    {
        AddComponent("gps-a", "text", """{ "id": "gps-a", "name": "G", "type": "Gps", "pinout": { "verified": true, "pads": [ { "label": "CHECKED", "function": "Other" } ] } }""");

        var summary = await Pipeline().RunAsync(null, force: true, CancellationToken.None);

        summary.Written.Should().Be(0);
        _extractor.Calls.Should().BeEmpty();
        summary.Problems.Should().ContainSingle(p => p.Contains("gps-a") && p.Contains("verified"));
        Catalog("gps-a")["pinout"]!["pads"]![0]!["label"]!.GetValue<string>().Should().Be("CHECKED");
    }

    [Fact]
    public async Task Component_without_a_catalog_file_is_reported_not_extracted()
    {
        var folder = Path.Combine(_layout.DatasheetsDir, "orphan");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "sheet.md"), "text");

        var summary = await Pipeline().RunAsync(null, false, CancellationToken.None);

        summary.Problems.Should().ContainSingle(p => p.Contains("orphan") && p.Contains("ingest"));
        _extractor.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Only_the_requested_component_is_processed()
    {
        AddComponent("gps-a", "a");
        AddComponent("gps-b", "b");

        await Pipeline().RunAsync("gps-b", false, CancellationToken.None);

        _extractor.Calls.Select(c => c.Id).Should().Equal("gps-b");
    }

    [Fact]
    public async Task One_failing_component_does_not_stop_the_others()
    {
        AddComponent("gps-a", "a");
        AddComponent("gps-b", "b");
        _extractor.FailFor.Add("gps-a");

        var summary = await Pipeline().RunAsync(null, false, CancellationToken.None);

        summary.Written.Should().Be(1);
        summary.Problems.Should().ContainSingle(p => p.Contains("gps-a"));
        Catalog("gps-b")["pinout"].Should().NotBeNull();
        Catalog("gps-a")["pinout"].Should().BeNull();
    }

    [Fact]
    public async Task Pdf_pages_come_from_the_vision_cache_only()
    {
        var folder = Path.Combine(_layout.DatasheetsDir, "fc-a");
        Directory.CreateDirectory(folder);
        var pdf = Path.Combine(folder, "sheet.pdf");
        File.WriteAllBytes(pdf, DocumentLoaderTests.BuildPdf("Alpha", "Beta"));
        Directory.CreateDirectory(_layout.CacheDir);
        File.WriteAllText(Path.Combine(_layout.CacheDir, DiagramDescriber.CacheKey(pdf, 2) + ".md"), "CACHED PINOUT PAGE");
        Directory.CreateDirectory(_layout.CatalogDir);
        File.WriteAllText(CatalogFile("fc-a"), """{ "id": "fc-a", "name": "FC", "type": "FlightController" }""");

        await Pipeline().RunAsync(null, false, CancellationToken.None);

        var text = _extractor.Calls.Should().ContainSingle().Subject.Text;
        text.Should().Contain("CACHED PINOUT PAGE").And.Contain("page 2").And.NotContain("page 1");
    }

    [Fact]
    public async Task Pdf_without_any_cached_transcription_asks_for_an_ingest_first()
    {
        var folder = Path.Combine(_layout.DatasheetsDir, "fc-a");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "sheet.pdf"), DocumentLoaderTests.BuildPdf("Alpha"));
        Directory.CreateDirectory(_layout.CatalogDir);
        File.WriteAllText(CatalogFile("fc-a"), """{ "id": "fc-a", "name": "FC", "type": "FlightController" }""");

        var summary = await Pipeline().RunAsync(null, false, CancellationToken.None);

        summary.Problems.Should().ContainSingle(p => p.Contains("fc-a") && p.Contains("--vision-all"));
        _extractor.Calls.Should().BeEmpty();
    }
}
