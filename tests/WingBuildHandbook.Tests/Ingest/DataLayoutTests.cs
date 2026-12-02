using FluentAssertions;
using WingBuildHandbook.Core.Ingest;

namespace WingBuildHandbook.Tests.Ingest;

public class DataLayoutTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fpv-data").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void EnumerateDocuments_assigns_component_id_from_folder()
    {
        var sheetDir = Path.Combine(_root, "datasheets", "Matek F405 WTE");
        Directory.CreateDirectory(sheetDir);
        File.WriteAllText(Path.Combine(sheetDir, "a.md"), "fc");
        File.WriteAllText(Path.Combine(sheetDir, "notes.txt"), "ignored? no, txt is allowed");
        File.WriteAllText(Path.Combine(sheetDir, "image.png"), "binary");
        Directory.CreateDirectory(Path.Combine(_root, "guides"));
        File.WriteAllText(Path.Combine(_root, "guides", "g.md"), "guide");

        var items = new DataLayout(_root).EnumerateDocuments().ToList();

        items.Should().HaveCount(3);
        items.Where(i => i.DocType == DocType.Datasheet).Should().HaveCount(2)
            .And.AllSatisfy(i => i.ComponentId.Should().Be("matek-f405-wte"));
        var guide = items.Single(i => i.DocType == DocType.Guide);
        guide.ComponentId.Should().BeNull();
        guide.Path.Should().EndWith("g.md");
    }

    [Fact]
    public void Paths_are_under_root()
    {
        var layout = new DataLayout(_root);

        layout.CatalogDir.Should().Be(Path.Combine(_root, "catalog"));
        layout.CacheDir.Should().Be(Path.Combine(_root, ".cache"));
    }

    [Fact]
    public void Missing_folders_yield_nothing()
    {
        new DataLayout(_root).EnumerateDocuments().Should().BeEmpty();
    }
}
