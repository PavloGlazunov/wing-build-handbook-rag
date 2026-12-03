using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class CatalogStoreTests
{
    public static readonly string TestCatalogDir = Path.Combine(AppContext.BaseDirectory, "TestData", "catalog");

    [Fact]
    public void Load_reads_all_json_and_round_trips_enums_as_strings()
    {
        var store = CatalogStore.Load(TestCatalogDir);

        store.All.Should().HaveCount(4);
        var fc = store.Get("matek-f405-wte")!;
        fc.Type.Should().Be(ComponentType.FlightController);
        fc.PowerInput.Should().Be(PowerInput.BatteryDirect);
        fc.BecOutputs.Should().HaveCount(3);
        fc.BecOutputs[0].Should().Be(new BecOutput(5, 2));
        fc.Protocols.Should().Contain("CRSF");
        fc.CurrentDrawA.Should().BeNull();

        store.Get("betafpv-elrs-900-rx")!.FrequencyBand.Should().Be(FrequencyBand.Band900MHz);
        store.Get("walksnail-avatar-vtx")!.VideoSystem.Should().Be(VideoSystem.DigitalHd);
    }

    [Fact]
    public void Missing_optional_fields_default_to_null_and_empty_lists()
    {
        var gps = CatalogStore.Load(TestCatalogDir).Get("matek-m10q-5883")!;

        gps.CellsMin.Should().BeNull();
        gps.UartCount.Should().BeNull();
        gps.BecOutputs.Should().BeEmpty();
        gps.Features.Should().ContainSingle();
    }

    [Fact]
    public void Load_throws_with_file_name_on_invalid_enum()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "quad.json"), """{ "id": "quad", "name": "Q", "type": "Quadcopter" }""");

        var act = () => CatalogStore.Load(dir.Path);

        act.Should().Throw<InvalidDataException>().WithMessage("*quad.json*");
    }

    [Fact]
    public void Load_throws_with_file_name_on_malformed_json()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "broken.json"), "{ not json");

        var act = () => CatalogStore.Load(dir.Path);

        act.Should().Throw<InvalidDataException>().WithMessage("*broken.json*");
    }

    [Fact]
    public void Load_throws_when_id_is_missing_or_differs_from_file_name()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.json"), """{ "id": "b", "name": "X", "type": "Gps" }""");

        var act = () => CatalogStore.Load(dir.Path);

        act.Should().Throw<InvalidDataException>().WithMessage("*a.json*").WithMessage("*'b'*");
    }

    [Fact]
    public void Get_is_case_insensitive_on_id() =>
        CatalogStore.Load(TestCatalogDir).Get("MATEK-F405-WTE").Should().NotBeNull();

    [Fact]
    public void Get_unknown_id_returns_null() =>
        CatalogStore.Load(TestCatalogDir).Get("nope").Should().BeNull();

    [Fact]
    public void Missing_directory_yields_empty_catalog() =>
        CatalogStore.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).All.Should().BeEmpty();

    [Fact]
    public void Serialize_writes_camel_case_string_enums_and_nulls()
    {
        var component = new Component { Id = "x", Name = "X", Type = ComponentType.Servo, PowerInput = PowerInput.Bec5V };

        var json = CatalogJson.Serialize(component);

        json.Should().Contain("\"type\": \"Servo\"").And.Contain("\"powerInput\": \"Bec5V\"").And.Contain("\"weightGrams\": null");
    }

    internal sealed class TempDir : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("fpv-catalog").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
