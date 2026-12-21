using FluentAssertions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using static WingBuildHandbook.Tests.Compatibility.TestComponents;

namespace WingBuildHandbook.Tests.Compatibility;

public class PropulsionRequestFactoryTests
{
    private static Component Part(string name, ComponentType type, double? weight = null, int? cellsMin = null, int? cellsMax = null) =>
        new() { Id = name.ToLowerInvariant(), Name = name, Type = type, WeightGrams = weight, CellsMin = cellsMin, CellsMax = cellsMax };

    [Fact]
    public void FromParts_CatalogParts_FillsWingBatteryAndMotorFromThem()
    {
        // Arrange
        List<PartQty> parts = [Airframe(areaDm2: 23, spanMm: 860).X(), Battery(cells: 4).X(), Motor().X(2)];

        // Act
        var (request, notes) = PropulsionRequestFactory.FromParts(parts, new PropulsionOverrides());

        // Assert
        request.AuwG.Should().Be(500 + 500 + 2 * 100);
        request.WingAreaDm2.Should().Be(23);
        request.WingspanMm.Should().Be(860);
        request.Cells.Should().Be(4);
        request.CellV.Should().Be(3.6);
        request.MotorCount.Should().Be(2);
        request.Preset.Should().Be(MissionPreset.LongRange);
        notes.Should().BeEmpty();
    }

    [Fact]
    public void FromParts_ExplicitNumbers_WinOverCatalogValues()
    {
        // Arrange
        List<PartQty> parts = [Airframe(areaDm2: 23).X(), Battery(cells: 4).X(), Motor().X()];
        var given = new PropulsionOverrides(AuwG: 900, WingAreaDm2: 30, Cells: 6, MotorCount: 2, Preset: MissionPreset.Sport);

        // Act
        var (request, _) = PropulsionRequestFactory.FromParts(parts, given);

        // Assert
        request.AuwG.Should().Be(900);
        request.WingAreaDm2.Should().Be(30);
        request.Cells.Should().Be(6);
        request.MotorCount.Should().Be(2);
        request.Preset.Should().Be(MissionPreset.Sport);
    }

    [Fact]
    public void FromParts_PayloadGiven_AddsItToThePartsWeight()
    {
        // Arrange
        List<PartQty> parts = [Airframe(weight: 400).X(), Battery(weight: 300).X()];

        // Act
        var (request, _) = PropulsionRequestFactory.FromParts(parts, new PropulsionOverrides(PayloadG: 150));

        // Assert
        request.AuwG.Should().Be(850);
    }

    [Fact]
    public void FromParts_BatteryWithoutWeightAndNoAuw_ThrowsAskingForAuw()
    {
        // Arrange
        var battery = Part("Battery", ComponentType.Battery, cellsMin: 4, cellsMax: 4);
        List<PartQty> parts = [Airframe().X(), battery.X()];

        // Act
        var act = () => PropulsionRequestFactory.FromParts(parts, new PropulsionOverrides());

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage("*Battery*all-up weight*auwG*");
    }

    [Fact]
    public void FromParts_BatteryWithoutWeightButExplicitAuw_DoesNotThrow()
    {
        // Arrange
        var battery = Part("Battery", ComponentType.Battery, cellsMin: 4, cellsMax: 4);
        List<PartQty> parts = [Airframe().X(), battery.X()];

        // Act
        var (request, notes) = PropulsionRequestFactory.FromParts(parts, new PropulsionOverrides(AuwG: 1000));

        // Assert
        request.AuwG.Should().Be(1000);
        notes.Should().BeEmpty();
    }

    [Fact]
    public void FromParts_SmallPartWithoutWeight_NotesItIsExcluded()
    {
        // Arrange
        var gps = Part("GPS", ComponentType.Gps);
        List<PartQty> parts = [Airframe().X(), Battery().X(), gps.X()];

        // Act
        var (_, notes) = PropulsionRequestFactory.FromParts(parts, new PropulsionOverrides());

        // Assert
        notes.Should().ContainSingle().Which.Should().Contain("Weight unknown for GPS");
    }

    [Fact]
    public void FromParts_BatteryWithCellRange_NotesTheMinimumWasTaken()
    {
        // Arrange
        var battery = Part("Battery", ComponentType.Battery, weight: 500, cellsMin: 3, cellsMax: 6);
        List<PartQty> parts = [Airframe().X(), battery.X()];

        // Act
        var (request, notes) = PropulsionRequestFactory.FromParts(parts, new PropulsionOverrides());

        // Assert
        request.Cells.Should().Be(3);
        notes.Should().ContainSingle().Which.Should().Contain("minimum, 3S of 3–6S");
    }

    [Fact]
    public void FromParts_NoWeightAnywhere_ThrowsAskingForAuw()
    {
        // Arrange
        List<PartQty> parts = [Part("GPS", ComponentType.Gps).X()];

        // Act
        var act = () => PropulsionRequestFactory.FromParts(parts, new PropulsionOverrides());

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage("*all-up weight unknown*");
    }
}
