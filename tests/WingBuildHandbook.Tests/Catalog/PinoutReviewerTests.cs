using System.Text.Json.Nodes;
using FluentAssertions;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Tests.Ingest;

namespace WingBuildHandbook.Tests.Catalog;

public class PinoutReviewerTests : IDisposable
{
    private const string Id = "matek-f405-wte";

    private readonly string _root = Directory.CreateTempSubdirectory("fpv-review").FullName;
    private readonly DataLayout _layout;
    private readonly DiagramDescriber _describer;
    private readonly PinoutReviewer _reviewer;

    public PinoutReviewerTests()
    {
        _layout = new DataLayout(_root);
        _describer = new DiagramDescriber(_layout.CacheDir, (_, _) => throw new InvalidOperationException("the reviewer must never call a vision model"));
        _reviewer = new PinoutReviewer(_layout, _describer);
        Directory.CreateDirectory(_layout.CatalogDir);
        Directory.CreateDirectory(_layout.CacheDir);
        Directory.CreateDirectory(Path.Combine(_layout.DatasheetsDir, "Matek F405 WTE"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string CatalogFile(string id = Id) => Path.Combine(_layout.CatalogDir, id + ".json");

    private void WriteCatalog(string id = Id, bool verified = false, string? withPinout = "", string name = "Matek F405-WTE")
    {
        var pinout = withPinout is null ? "" : $$"""
            ,"pinout": {"verified": {{verified.ToString().ToLowerInvariant()}}, "pads": [
              {"label": "Tx5", "function": "UartTx", "group": "UART5", "voltageV": null, "note": "", "suggestedFor": ""},
              {"label": "Rx5", "function": "UartRx", "group": "UART5", "voltageV": null, "note": "", "suggestedFor": ""},
              {"label": "4V5", "function": "Power", "group": "", "voltageV": 4.5, "note": "\u00B0C-safe", "suggestedFor": ""}
            ]}
            """;
        File.WriteAllText(CatalogFile(id), $$"""{"id": "{{id}}", "name": "{{name}}", "type": "FlightController", "uartCount": 6{{pinout}}}""");
    }

    private void WriteSheet(string file, string text) => File.WriteAllText(Path.Combine(_layout.DatasheetsDir, "Matek F405 WTE", file), text);

    [Fact]
    public void List_ComponentsWithAndWithoutPinout_ListsOnlyThoseWithOneUnverifiedFirst()
    {
        // Arrange
        WriteCatalog("a-verified", verified: true, name: "Alpha");
        WriteCatalog("b-open", verified: false, name: "Bravo");
        WriteCatalog("c-none", withPinout: null, name: "Charlie");

        // Act
        var items = _reviewer.List();

        // Assert
        items.Select(i => i.ComponentId).Should().Equal("b-open", "a-verified");
        items[0].PadCount.Should().Be(3);
        items[1].Verified.Should().BeTrue();
    }

    [Fact]
    public void List_NoCatalogDirectory_IsEmpty()
    {
        // Arrange
        Directory.Delete(_layout.CatalogDir);

        // Act
        var items = _reviewer.List();

        // Assert
        items.Should().BeEmpty();
    }

    [Fact]
    public void Load_UnknownOrPinoutlessComponent_ReturnsNull()
    {
        // Arrange
        WriteCatalog("c-none", withPinout: null);

        // Act
        var unknown = _reviewer.Load("nope");
        var pinoutless = _reviewer.Load("c-none");

        // Assert
        unknown.Should().BeNull();
        pinoutless.Should().BeNull();
    }

    [Theory]
    [InlineData("..\\catalog\\matek-f405-wte")]
    [InlineData("../catalog/matek-f405-wte")]
    [InlineData("matek-f405-wte.json")]
    public void Load_IdThatIsAPathNotAnId_ReturnsNull(string id)
    {
        // Arrange
        WriteCatalog();

        // Act
        var review = _reviewer.Load(id);

        // Assert
        review.Should().BeNull();
    }

    [Fact]
    public void Load_MarkdownDatasheet_ReturnsPadsAndItsTextAsAPage()
    {
        // Arrange
        WriteCatalog();
        WriteSheet("pads.md", "UART5 pads Tx5 Rx5, power 4V5");

        // Act
        var review = _reviewer.Load("MATEK-F405-WTE");

        // Assert
        review.Should().NotBeNull();
        review!.ComponentId.Should().Be(Id);
        review.Pinout.Pads.Select(p => p.Label).Should().Equal("Tx5", "Rx5", "4V5");
        review.Pages.Should().ContainSingle().Which.Should().BeEquivalentTo(new ReviewPage("pads.md", null, false, "UART5 pads Tx5 Rx5, power 4V5", false));
    }

    [Fact]
    public void Load_PdfWithCachedTranscription_ShowsTranscriptionInsteadOfTextLayer()
    {
        // Arrange
        WriteCatalog();
        var pdf = Path.Combine(_layout.DatasheetsDir, "Matek F405 WTE", "sheet.pdf");
        File.WriteAllBytes(pdf, DocumentLoaderTests.BuildPdf("Alpha", "Beta"));
        File.WriteAllText(Path.Combine(_layout.CacheDir, DiagramDescriber.CacheKey(pdf, 2) + ".md"), "vision: Tx5 Rx5");

        // Act
        var review = _reviewer.Load(Id)!;

        // Assert
        review.Pages.Should().HaveCount(2);
        review.Pages[0].Should().Match<ReviewPage>(p => p.IsPdf && p.Page == 1 && !p.FromVision && p.Text.Contains("Alpha"));
        review.Pages[1].Should().Match<ReviewPage>(p => p.Page == 2 && p.FromVision && p.Text == "vision: Tx5 Rx5");
    }

    [Fact]
    public void SuggestPage_PicksThePageNamingMostLabelsAsWholeWords()
    {
        // Arrange
        PinoutPad[] pads = [new("Tx5", PinFunction.UartTx), new("Rx5", PinFunction.UartRx), new("4V5", PinFunction.Power), new("G", PinFunction.Ground)];
        ReviewPage[] pages =
        [
            new("a.pdf", 1, true, "General notes about G and Tx5 only", false),
            new("a.pdf", 2, true, "Pads: TX5, rx5 and 4V5 (UART5)", false),
            new("a.pdf", 3, true, "Tx50 Rx50", false),
        ];

        // Act
        var index = PinoutReviewer.SuggestPage(pads, pages);

        // Assert
        index.Should().Be(1);
    }

    [Fact]
    public void SuggestPage_LabelsWithSeparators_MatchTheirPartsOnThePage()
    {
        // Arrange
        PinoutPad[] pads = [new("UART1_TX", PinFunction.UartTx), new("UART1_RX", PinFunction.UartRx), new("5V_IN", PinFunction.Power), new("SDA/SCL", PinFunction.Other)];
        ReviewPage[] pages =
        [
            new("a.pdf", 1, true, "Cover. UART1 only.", false),
            new("a.pdf", 2, true, "UART1 TX / UART1 RX, 5V IN, SDA-SCL", false),
        ];

        // Act
        var index = PinoutReviewer.SuggestPage(pads, pages);

        // Assert
        index.Should().Be(1);
    }

    [Fact]
    public void Load_CatalogFileWithCommentAndTrailingComma_Loads()
    {
        // Arrange: CatalogJson accepts both, so this page must too.
        File.WriteAllText(CatalogFile(), """
            {"id": "matek-f405-wte", "name": "Matek", "type": "FlightController", // hand edited
             "pinout": {"verified": false, "pads": [{"label": "Tx5", "function": "UartTx", "group": "", "voltageV": null, "note": "", "suggestedFor": ""},]}}
            """);

        // Act
        var review = _reviewer.Load(Id);

        // Assert
        review.Should().NotBeNull();
        review!.Pinout.Pads.Should().ContainSingle();
    }

    [Fact]
    public void SuggestPage_NoPageNamesAnyLabel_ReturnsFirstPage()
    {
        // Arrange
        PinoutPad[] pads = [new("Tx5", PinFunction.UartTx)];
        ReviewPage[] pages = [new("a.md", null, false, "nothing", false), new("b.md", null, false, "here", false)];

        // Act
        var index = PinoutReviewer.SuggestPage(pads, pages);

        // Assert
        index.Should().Be(0);
    }

    [Fact]
    public async Task SetVerifiedAsync_MatchingVersion_SetsOnlyTheFlag()
    {
        // Arrange
        WriteCatalog();
        var version = _reviewer.Load(Id)!.Version;
        var before = JsonNode.Parse(File.ReadAllText(CatalogFile()))!.AsObject();

        // Act
        var outcome = await _reviewer.SetVerifiedAsync(Id, true, version, CancellationToken.None);

        // Assert
        outcome.Should().Be(VerifyOutcome.Done);
        var after = JsonNode.Parse(File.ReadAllText(CatalogFile()))!.AsObject();
        after["pinout"]!["verified"]!.GetValue<bool>().Should().BeTrue();
        before["pinout"]!.AsObject().Remove("verified");
        after["pinout"]!.AsObject().Remove("verified");
        after.ToJsonString().Should().Be(before.ToJsonString(), "every other field is kept");
        File.ReadAllText(CatalogFile()).Should().Contain("\\u00B0C-safe", "escaping matches PinoutPipeline, so files it wrote stay byte-identical");
        _reviewer.Load(Id)!.Version.Should().Be(version, "the flag is not part of the version");
    }

    [Fact]
    public async Task SetVerifiedAsync_PadsChangedSinceTheyWereShown_WritesNothing()
    {
        // Arrange
        WriteCatalog();
        var shown = _reviewer.Load(Id)!.Version;
        File.WriteAllText(CatalogFile(), File.ReadAllText(CatalogFile()).Replace("Tx5", "Tx6"));
        var changed = File.ReadAllText(CatalogFile());

        // Act
        var outcome = await _reviewer.SetVerifiedAsync(Id, true, shown, CancellationToken.None);

        // Assert
        outcome.Should().Be(VerifyOutcome.Stale);
        File.ReadAllText(CatalogFile()).Should().Be(changed);
    }

    [Fact]
    public async Task SetVerifiedAsync_UnknownAndPinoutless_ReportTheirOutcome()
    {
        // Arrange
        WriteCatalog("c-none", withPinout: null);

        // Act
        var unknown = await _reviewer.SetVerifiedAsync("nope", true, "x", CancellationToken.None);
        var none = await _reviewer.SetVerifiedAsync("c-none", true, "x", CancellationToken.None);

        // Assert
        unknown.Should().Be(VerifyOutcome.UnknownComponent);
        none.Should().Be(VerifyOutcome.NoPinout);
    }

    [Fact]
    public async Task SetVerifiedAsync_ThenFalse_CanTakeTheMarkBack()
    {
        // Arrange
        WriteCatalog(verified: true);
        var version = _reviewer.Load(Id)!.Version;

        // Act
        var outcome = await _reviewer.SetVerifiedAsync(Id, false, version, CancellationToken.None);

        // Assert
        outcome.Should().Be(VerifyOutcome.Done);
        _reviewer.Load(Id)!.Pinout.Verified.Should().BeFalse();
    }

    [Fact]
    public void RenderPage_PdfOfTheComponent_ReturnsPng()
    {
        // Arrange
        WriteCatalog();
        File.WriteAllBytes(Path.Combine(_layout.DatasheetsDir, "Matek F405 WTE", "sheet.pdf"), DocumentLoaderTests.BuildPdf("Alpha", "Beta"));

        // Act
        var png = _reviewer.RenderPage(Id, "sheet.pdf", 2);

        // Assert
        png.Should().NotBeNull();
        png!.Take(4).Should().Equal(0x89, 0x50, 0x4E, 0x47);
    }

    [Theory]
    [InlineData("sheet.pdf", 0)]
    [InlineData("sheet.pdf", 3)]
    [InlineData("other.pdf", 1)]
    [InlineData("..\\sheet.pdf", 1)]
    [InlineData("notes.md", 1)]
    public void RenderPage_OutOfRangeUnknownOrNotAPdf_ReturnsNull(string source, int page)
    {
        // Arrange
        WriteCatalog();
        var folder = Path.Combine(_layout.DatasheetsDir, "Matek F405 WTE");
        File.WriteAllBytes(Path.Combine(folder, "sheet.pdf"), DocumentLoaderTests.BuildPdf("Alpha", "Beta"));
        File.WriteAllText(Path.Combine(folder, "notes.md"), "text");
        File.WriteAllBytes(Path.Combine(_root, "other.pdf"), DocumentLoaderTests.BuildPdf("x"));

        // Act
        var png = _reviewer.RenderPage(Id, source, page);

        // Assert
        png.Should().BeNull();
    }

    [Fact]
    public void RenderPage_PdfOfAnotherComponent_ReturnsNull()
    {
        // Arrange
        WriteCatalog();
        Directory.CreateDirectory(Path.Combine(_layout.DatasheetsDir, "Other Board"));
        File.WriteAllBytes(Path.Combine(_layout.DatasheetsDir, "Other Board", "theirs.pdf"), DocumentLoaderTests.BuildPdf("x"));

        // Act
        var png = _reviewer.RenderPage(Id, "theirs.pdf", 1);

        // Assert
        png.Should().BeNull();
    }

    [SkippableFact]
    public async Task SetVerifiedAsync_EveryRepoCatalogFileWithAPinout_IsRewrittenByteForByteWhenTheFlagStays()
    {
        // Arrange: a verify click must change one line in git, not reformat the file.
        var repoCatalog = RepoCatalogTests.FindRepoDataDir();
        Skip.If(repoCatalog is null, "running outside the repo checkout");
        var repoLayout = new DataLayout(Path.GetDirectoryName(repoCatalog)!);
        var copy = Directory.CreateTempSubdirectory("fpv-review-copy").FullName;
        try
        {
            var copyLayout = new DataLayout(copy);
            Directory.CreateDirectory(copyLayout.CatalogDir);
            foreach (var file in Directory.EnumerateFiles(repoLayout.CatalogDir, "*.json")) File.Copy(file, Path.Combine(copyLayout.CatalogDir, Path.GetFileName(file)));
            var reviewer = new PinoutReviewer(copyLayout, _describer);

            // Act
            List<string> changed = [];
            foreach (var item in reviewer.List())
            {
                var file = Path.Combine(copyLayout.CatalogDir, item.ComponentId + ".json");
                var before = File.ReadAllText(file);
                var outcome = await reviewer.SetVerifiedAsync(item.ComponentId, item.Verified, reviewer.Load(item.ComponentId)!.Version, CancellationToken.None);
                outcome.Should().Be(VerifyOutcome.Done);
                if (File.ReadAllText(file).ReplaceLineEndings() != before.ReplaceLineEndings()) changed.Add(item.ComponentId);
            }

            // Assert
            changed.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }
}
