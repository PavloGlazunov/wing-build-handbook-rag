using FluentAssertions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using static WingBuildHandbook.Tests.Compatibility.TestComponents;

namespace WingBuildHandbook.Tests.Compatibility;

public class BuildEstimatorTests
{
    [Fact]
    public void Get_EachMissionPreset_ReturnsDocumentedCoefficients()
    {
        // Arrange
        // Act
        var longRange = MissionPresets.Get(MissionPreset.LongRange);
        var trainer = MissionPresets.Get(MissionPreset.Trainer);
        var sport = MissionPresets.Get(MissionPreset.Sport);
        var glider = MissionPresets.Get(MissionPreset.Glider);
        var racer = MissionPresets.Get(MissionPreset.Racer);

        // Assert
        longRange.Should().Be(new MissionCoefficients(1.4, 0.35, 90));
        trainer.Should().Be(new MissionCoefficients(1.5, 0.5, 130));
        sport.Should().Be(new MissionCoefficients(2.0, 0.8, 200));
        glider.Should().Be(new MissionCoefficients(1.3, 0.3, 70));
        racer.Should().Be(new MissionCoefficients(3.0, 1.2, 350));
    }

    [Fact]
    public void Estimate_NanoTalonLikeBuild_StallSpeedFollowsWingLoading()
    {
        // Arrange
        // AUW 860 g on 23 dm² with Cl 1.0 → v = sqrt(2·m·g / (ρ·S·Cl)) = 7.74 m/s ≈ 27.9 km/h
        PartQty[] parts = [Airframe(weight: 500).X(), Battery(weight: 360).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts);

        // Assert
        estimate.TotalWeightG.Should().Be(860);
        estimate.WingLoadingGdm2.Should().BeApproximately(37.4, 0.1);
        estimate.StallSpeedKmh.Should().BeApproximately(27.9, 0.3);
    }

    [Fact]
    public void Estimate_NoCruiseSpeedGiven_DefaultsToPresetRatioTimesStall()
    {
        // Arrange
        PartQty[] parts = [Airframe(preset: MissionPreset.LongRange).X(), Battery(weight: 360).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts);

        // Assert
        estimate.CruiseSpeedKmh.Should().BeApproximately(estimate.StallSpeedKmh!.Value * 1.4, 0.1);
    }

    [Fact]
    public void Estimate_ExplicitCruiseSpeed_OverridesPreset()
    {
        // Arrange
        PartQty[] parts = [Airframe().X(), Battery().X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 60);

        // Assert
        estimate.CruiseSpeedKmh.Should().Be(60);
        estimate.Assumptions.Should().Contain(a => a.Contains("60"));
    }

    [Fact]
    public void Estimate_PresetPowerModel_UsesPresetPerKgForPowerAndThrust()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500).X(), Battery(weight: 500).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts, preset: MissionPreset.LongRange, powerModel: PowerModel.Preset);

        // Assert
        estimate.TotalWeightG.Should().Be(1000);
        estimate.RequiredPowerW.Should().BeApproximately(90, 0.01);
        estimate.RequiredThrustG.Should().BeApproximately(350, 0.01);
    }

    [Fact]
    public void Estimate_PresetArgument_OverridesAirframePresetAndRecordsDefault()
    {
        // Arrange
        var parts = new[] { Airframe(weight: 500, preset: MissionPreset.Glider).X(), Battery(weight: 500).X() };
        PartQty[] noPresetParts = [Airframe(weight: 500, preset: null).X(), Battery(weight: 500).X()];

        // Act
        var racer = BuildEstimator.Estimate(parts, preset: MissionPreset.Racer, powerModel: PowerModel.Preset);
        var glider = BuildEstimator.Estimate(parts, powerModel: PowerModel.Preset);
        var noPreset = BuildEstimator.Estimate(noPresetParts, powerModel: PowerModel.Preset);

        // Assert
        racer.RequiredPowerW.Should().BeApproximately(350, 0.01);
        glider.RequiredPowerW.Should().BeApproximately(70, 0.01);
        noPreset.RequiredPowerW.Should().BeApproximately(90, 0.01);
        noPreset.Assumptions.Should().Contain(a => a.Contains("LongRange"));
    }

    [Fact]
    public void Estimate_BatteryEnergyKnown_FlightTimeAndRangeComeFromEnergy()
    {
        // Arrange
        // 8000 mAh · 4 · 3.6 V = 115.2 Wh; usable 80 % = 92.16 Wh; at 90 W → 1.024 h = 61.44 min
        PartQty[] parts = [Airframe(weight: 500).X(), Battery(weight: 500).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts, preset: MissionPreset.LongRange, cruiseSpeedKmh: 50, powerModel: PowerModel.Preset);

        // Assert
        estimate.EnergyWh.Should().BeApproximately(115.2, 0.01);
        estimate.CruiseCurrentA.Should().BeApproximately(90 / 14.4, 0.01);
        estimate.FlightTimeMin.Should().BeApproximately(61.44, 0.05);
        estimate.RangeKm.Should().BeApproximately(1.024 * 50, 0.05);
    }

    [Theory]
    [InlineData(1800.0, MotorCheck.Ok)]
    [InlineData(360.0, MotorCheck.Marginal)]      // 0.94 × required 385 g
    [InlineData(200.0, MotorCheck.Insufficient)]
    [InlineData(null, MotorCheck.Unknown)]
    public void Estimate_MotorThrustVersusRequired_ReturnsExpectedMotorCheck(double? thrust, MotorCheck expected)
    {
        // Arrange
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X(), Motor(thrust: thrust, weight: 100).X() };

        // Act
        var estimate = BuildEstimator.Estimate(parts, preset: MissionPreset.LongRange);

        // Assert
        estimate.RequiredThrustG.Should().BeApproximately(385, 0.01);
        estimate.MotorCheck.Should().Be(expected);
    }

    [Fact]
    public void Estimate_Payload_AddsToWeightAndMarginUsesMtow()
    {
        // Arrange
        PartQty[] parts = [Airframe(mtow: 1100, weight: 500).X(), Battery(weight: 300).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts, payloadG: 100);

        // Assert
        estimate.TotalWeightG.Should().Be(900);
        estimate.PayloadMarginG.Should().Be(200);
    }

    [Fact]
    public void Estimate_NoAirframe_OnlyWeightAndEnergyAreKnown()
    {
        // Arrange
        PartQty[] parts = [Fc().X(), Battery(weight: 500).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts);

        // Assert
        estimate.TotalWeightG.Should().Be(510);
        estimate.EnergyWh.Should().BeApproximately(115.2, 0.01);
        estimate.StallSpeedKmh.Should().BeNull();
        estimate.CruiseSpeedKmh.Should().BeNull();
        estimate.RangeKm.Should().BeNull();
        estimate.MotorCheck.Should().Be(MotorCheck.Unknown);
        estimate.Assumptions.Should().Contain(a => a.Contains("no airframe", StringComparison.OrdinalIgnoreCase));
        estimate.VerificationHint.Should().BeNull();
    }

    [Fact]
    public void Estimate_NoBattery_EnergyAndRangeAreUnknown()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500).X(), Fc().X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts);

        // Assert
        estimate.StallSpeedKmh.Should().NotBeNull();
        estimate.EnergyWh.Should().BeNull();
        estimate.FlightTimeMin.Should().BeNull();
        estimate.Assumptions.Should().Contain(a => a.Contains("no battery", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Estimate_AirframeAndBattery_VerificationHintContainsAuwWingspanAndCells()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500).X(), Battery(cells: 4, weight: 360).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts);

        // Assert
        estimate.VerificationHint.Should().Contain("860").And.Contain("860 mm").And.Contain("4S").And.Contain("propeller calculator");
    }

    [Fact]
    public void Estimate_ZeroAllUpWeight_ReturnsUnknownMotorCheckNotOk()
    {
        // Arrange
        var airframe = new Component { Id = "w", Name = "Wing", Type = ComponentType.Airframe, WingAreaDm2 = 23, MaxTakeoffWeightG = 1000 };
        PartQty[] weightlessParts = [airframe.X(), new Component { Id = "m", Name = "M", Type = ComponentType.Motor, MaxThrustG = 1800 }.X()];

        // Act
        var estimate = BuildEstimator.Estimate([airframe.X(), Motor(thrust: 1800, weight: 100).X()]);
        var weightless = BuildEstimator.Estimate(weightlessParts);

        // Assert
        estimate.TotalWeightG.Should().Be(100);
        estimate.MotorCheck.Should().Be(MotorCheck.Ok);

        weightless.TotalWeightG.Should().Be(0);
        weightless.RequiredThrustG.Should().BeNull();
        weightless.StallSpeedKmh.Should().BeNull();
        weightless.MotorCheck.Should().Be(MotorCheck.Unknown);
        weightless.Assumptions.Should().Contain(a => a.Contains("all-up weight", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Estimate_UnknownPartWeight_IsReportedNotSilentlyDropped()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500).X(), new Component { Id = "x", Name = "Mystery", Type = ComponentType.Other }.X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts);

        // Assert
        estimate.TotalWeightG.Should().Be(500);
        estimate.Assumptions.Should().Contain(a => a.Contains("Mystery"));
    }
}
