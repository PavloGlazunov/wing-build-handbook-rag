using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class CatalogStoreTests
{
    public static readonly string TestCatalogDir = Path.Combine(AppContext.BaseDirectory, "TestData", "catalog");

    [Fact]
    public void Load_TestCatalogDirectory_ReadsAllJsonAndRoundTripsEnumsAsStrings()
    {
        // Arrange
        var directory = TestCatalogDir;

        // Act
        var store = CatalogStore.Load(directory);

        // Assert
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
    public void Load_ComponentWithoutOptionalFields_DefaultsToNullAndEmptyLists()
    {
        // Arrange
        var store = CatalogStore.Load(TestCatalogDir);

        // Act
        var gps = store.Get("matek-m10q-5883")!;

        // Assert
        gps.CellsMin.Should().BeNull();
        gps.UartCount.Should().BeNull();
        gps.BecOutputs.Should().BeEmpty();
        gps.Features.Should().ContainSingle();
    }

    [Fact]
    public void Load_InvalidEnumValue_ThrowsInvalidDataExceptionWithFileName()
    {
        // Arrange
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "quad.json"), """{ "id": "quad", "name": "Q", "type": "Quadcopter" }""");

        // Act
        var act = () => CatalogStore.Load(dir.Path);

        // Assert
        act.Should().Throw<InvalidDataException>().WithMessage("*quad.json*");
    }

    [Fact]
    public void Load_MalformedJson_ThrowsInvalidDataExceptionWithFileName()
    {
        // Arrange
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "broken.json"), "{ not json");

        // Act
        var act = () => CatalogStore.Load(dir.Path);

        // Assert
        act.Should().Throw<InvalidDataException>().WithMessage("*broken.json*");
    }

    [Fact]
    public void Load_IdMissingOrDifferentFromFileName_ThrowsInvalidDataException()
    {
        // Arrange
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.json"), """{ "id": "b", "name": "X", "type": "Gps" }""");

        // Act
        var act = () => CatalogStore.Load(dir.Path);

        // Assert
        act.Should().Throw<InvalidDataException>().WithMessage("*a.json*").WithMessage("*'b'*");
    }

    [Fact]
    public void Get_UppercaseId_ReturnsComponent()
    {
        // Arrange
        var store = CatalogStore.Load(TestCatalogDir);

        // Act
        var component = store.Get("MATEK-F405-WTE");

        // Assert
        component.Should().NotBeNull();
    }

    [Fact]
    public void Get_UnknownId_ReturnsNull()
    {
        // Arrange
        var store = CatalogStore.Load(TestCatalogDir);

        // Act
        var component = store.Get("nope");

        // Assert
        component.Should().BeNull();
    }

    [Fact]
    public void Load_MissingDirectory_ReturnsEmptyCatalog()
    {
        // Arrange
        var missingDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        // Act
        var store = CatalogStore.Load(missingDirectory);

        // Assert
        store.All.Should().BeEmpty();
    }

    [Fact]
    public void Serialize_ComponentWithNullField_WritesCamelCaseStringEnumsAndNulls()
    {
        // Arrange
        var component = new Component { Id = "x", Name = "X", Type = ComponentType.Servo, PowerInput = PowerInput.Bec5V };

        // Act
        var json = CatalogJson.Serialize(component);

        // Assert
        json.Should().Contain("\"type\": \"Servo\"").And.Contain("\"powerInput\": \"Bec5V\"").And.Contain("\"weightGrams\": null");
    }

    internal sealed class TempDir : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("fpv-catalog").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
