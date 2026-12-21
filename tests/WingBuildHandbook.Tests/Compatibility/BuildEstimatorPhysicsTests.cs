using FluentAssertions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using static WingBuildHandbook.Tests.Compatibility.TestComponents;

namespace WingBuildHandbook.Tests.Compatibility;

/// <summary>Drag-polar power, round-trip radius with wind and link-limited range. Expected values were computed by hand.</summary>
public class BuildEstimatorPhysicsTests
{
    // 1 kg all-up (500 g airframe + 500 g pack), 860 mm span, 23 dm², cruise 54 km/h = 15 m/s:
    // CL = 0.3095, AR = 3.216, CD = 0.06 + CL²/(π·0.65·AR) = 0.07459, drag 2.364 N, aero power 35.46 W,
    // electrical = aero / 0.5 = 70.93 W, L/D = 4.15.
    private static BuildEstimate OneKg(params PartQty[] extra) =>
        BuildEstimator.Estimate([Airframe(weight: 500).X(), Battery(weight: 500).X(), .. extra], cruiseSpeedKmh: 54);

    [Fact]
    public void Estimate_KnownAirframeGeometry_CruisePowerComesFromDragPolar()
    {
        // Arrange
        // Act
        var estimate = OneKg();

        // Assert
        estimate.PowerModel.Should().Be(PowerModel.Polar);
        estimate.RequiredPowerW.Should().BeApproximately(70.9, 0.2);
        estimate.LiftToDrag.Should().BeApproximately(4.15, 0.02);
        estimate.Assumptions.Should().Contain(a => a.Contains("drag polar", StringComparison.OrdinalIgnoreCase) && a.Contains("0.06") && a.Contains("default"));
    }

    [Fact]
    public void Estimate_PolarPower_FlightTimeFollowsPolarPower()
    {
        // Arrange
        // 115.2 Wh · 0.8 / 70.93 W = 1.299 h
        // Act
        var estimate = OneKg();

        // Assert
        estimate.FlightTimeMin.Should().BeApproximately(1.299 * 60, 0.5);
    }

    [Fact]
    public void Estimate_AirframeCd0_OverridesDefault()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500, cd0: 0.04).X(), Battery(weight: 500).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 54);

        // Assert
        estimate.RequiredPowerW.Should().BeApproximately(51.9, 0.2);
        estimate.Assumptions.Should().Contain(a => a.Contains("0.04") && a.Contains("catalog"));
    }

    [Fact]
    public void Estimate_ForcedPresetModel_GivesOldWattsPerKg()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500).X(), Battery(weight: 500).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts, powerModel: PowerModel.Preset);

        // Assert
        estimate.PowerModel.Should().Be(PowerModel.Preset);
        estimate.RequiredPowerW.Should().BeApproximately(90, 0.01);
        estimate.LiftToDrag.Should().BeNull();
    }

    [Fact]
    public void Estimate_MissingWingspan_FallsBackToPresetAndSaysSo()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500, spanMm: null).X(), Battery(weight: 500).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts);

        // Assert
        estimate.PowerModel.Should().Be(PowerModel.Preset);
        estimate.RequiredPowerW.Should().BeApproximately(90, 0.01);
        estimate.Assumptions.Should().Contain(a => a.Contains("wingspan", StringComparison.OrdinalIgnoreCase) && a.Contains("preset", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Estimate_AvionicsWithKnownCurrent_AddToCruisePowerAtRailVoltage()
    {
        // Arrange
        // GPS 0.05 A and RX 0.1 A on 5 V = 0.75 W; VTX 1.0 A straight from the 4S Li-ion pack (14.4 V) = 14.4 W
        PartQty[] avionics = [Gps().X(), Rx().X(), Vtx(currentA: 1.0).X()];

        // Act
        var withAvionics = OneKg(avionics);

        // Assert
        withAvionics.AvionicsW.Should().BeApproximately(15.15, 0.01);
        // level flight: drag = weight / (L/D), aero power = drag · speed, electrical = aero / 0.5; the extra parts also add weight
        var aeroW = withAvionics.TotalWeightG / 1000 * 9.81 * 15 / withAvionics.LiftToDrag!.Value;
        withAvionics.RequiredPowerW.Should().BeApproximately(aeroW / 0.5 + 15.15, 0.05);
    }

    [Fact]
    public void Estimate_Servos_DoNotCountAsContinuousAvionicsLoad()
    {
        // Arrange
        var servos = Servo(currentA: 0.6).X(2);

        // Act
        var estimate = OneKg(servos);

        // Assert
        estimate.AvionicsW.Should().BeApproximately(0, 1e-9);
    }

    [Fact]
    public void Estimate_AvionicsWithUnknownCurrent_AreNamedInAssumptions()
    {
        // Arrange
        var vtx = Vtx(currentA: null).X();

        // Act
        var estimate = OneKg(vtx);

        // Assert
        estimate.Assumptions.Should().Contain(a => a.Contains("VTX") && a.Contains("current", StringComparison.OrdinalIgnoreCase) && a.Contains("not included"));
    }

    [Fact]
    public void Estimate_PolarFarBelowPreset_IsFlaggedAsOptimistic()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500, cd0: 0.02).X(), Battery(weight: 500).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 54);

        // Assert
        estimate.RequiredPowerW.Should().BeApproximately(32.9, 0.2); // less than half of the 90 W preset
        estimate.Assumptions.Should().Contain(a => a.Contains("optimistic", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Estimate_WindAndReserve_RadiusAccountsForWindAndTwentyPercentReserve()
    {
        // Arrange
        // 8000 mAh Li-ion 4S: 115.2 Wh, 61.44 min at 90 W; usable 0.8 · 1.024 h at 30 and 70 km/h legs
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X() };

        // Act
        var calm = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 50, powerModel: PowerModel.Preset);
        var windy = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 50, windKmh: 20, powerModel: PowerModel.Preset);

        // Assert
        calm.RadiusKm.Should().BeApproximately(20.48, 0.05);
        windy.RadiusKm.Should().BeApproximately(17.2, 0.05);
        windy.WindKmh.Should().Be(20);
        windy.Assumptions.Should().Contain(a => a.Contains("20 %") && a.Contains("wind", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Estimate_WindAtCruiseSpeed_LeavesNoRadiusAndSaysWhy()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500).X(), Battery(weight: 500).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 50, windKmh: 50, powerModel: PowerModel.Preset);

        // Assert
        estimate.RadiusKm.Should().BeNull();
        estimate.Assumptions.Should().Contain(a => a.Contains("wind", StringComparison.OrdinalIgnoreCase) && a.Contains("airspeed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Estimate_ReceiverBand_ControlRangeUsesTypicalSensitivityAndDefaultTransmitterPower()
    {
        // Arrange
        var rx = Rx(band: FrequencyBand.Band2_4GHz).X();

        // Act
        var estimate = OneKg(rx);

        // Assert
        estimate.ControlRangeKm.Should().BeApproximately(13.8, 0.1);
        estimate.Assumptions.Should().Contain(a => a.Contains("250 mW") && a.Contains("transmitter", StringComparison.OrdinalIgnoreCase));
        estimate.Assumptions.Should().Contain(a => a.Contains("typical", StringComparison.OrdinalIgnoreCase) && a.Contains("-105"));
    }

    [Fact]
    public void Estimate_TransmitterPowerAndCatalogSensitivity_ReplaceDefaults()
    {
        // Arrange
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X(), Rx(band: FrequencyBand.Band2_4GHz, sensitivityDbm: -110).X() };

        // Act
        var estimate = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 54, controlTxPowerMw: 1000);

        // Assert
        // 1000 mW at -105 dBm is 27.58 km; -110 dBm adds 5 dB of budget
        estimate.ControlRangeKm.Should().BeApproximately(27.58 * Math.Pow(10, 5.0 / 20), 0.1);
        estimate.Assumptions.Should().NotContain(a => a.Contains("typical", StringComparison.OrdinalIgnoreCase) && a.Contains("sensitivity"));
    }

    [Fact]
    public void Estimate_NineHundredMhzReceiver_ControlLinkReachesFartherThanTwoPointFour()
    {
        // Arrange
        var rx = Rx(band: FrequencyBand.Band900MHz).X();

        // Act
        var estimate = OneKg(rx);

        // Assert
        estimate.ControlRangeKm.Should().BeApproximately(82.3, 0.3);
    }

    [Fact]
    public void Estimate_AnalogVtx_VideoRangeComesFromVtxPowerAndBand()
    {
        // Arrange
        var vtx = Vtx(VideoSystem.Analog, powerMw: 800, band: FrequencyBand.Band5_8GHz).X();

        // Act
        var estimate = OneKg(vtx);

        // Assert
        estimate.VideoRangeKm.Should().BeApproximately(1.85, 0.05);
        estimate.Assumptions.Should().Contain(a => a.Contains("video", StringComparison.OrdinalIgnoreCase) && a.Contains("-90"));
    }

    [Fact]
    public void Estimate_MissingLinkData_RangesAreUnknownAndAssumptionsSayWhatIsMissing()
    {
        // Arrange
        var vtx = Vtx(VideoSystem.Analog, powerMw: null, band: FrequencyBand.Band5_8GHz).X();

        // Act
        var estimate = OneKg(vtx);

        // Assert
        estimate.ControlRangeKm.Should().BeNull();
        estimate.VideoRangeKm.Should().BeNull();
        estimate.Assumptions.Should().Contain(a => a.Contains("receiver", StringComparison.OrdinalIgnoreCase) && a.Contains("control link", StringComparison.OrdinalIgnoreCase));
        estimate.Assumptions.Should().Contain(a => a.Contains("VTX", StringComparison.OrdinalIgnoreCase) && a.Contains("video link", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Estimate_BatteryRadiusAndLinks_LimitingFactorIsShortest()
    {
        // Arrange
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X() };
        var analogVtx = Vtx(VideoSystem.Analog, powerMw: 800, band: FrequencyBand.Band5_8GHz).X();

        // Act
        var batteryOnly = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 50, powerModel: PowerModel.Preset);
        var control = BuildEstimator.Estimate([.. parts, Rx(band: FrequencyBand.Band2_4GHz).X()], cruiseSpeedKmh: 50, powerModel: PowerModel.Preset); // 13.8 km < 20.5 km
        var video = BuildEstimator.Estimate([.. parts, Rx(band: FrequencyBand.Band2_4GHz).X(), analogVtx], cruiseSpeedKmh: 50, powerModel: PowerModel.Preset);
        var longLink = BuildEstimator.Estimate([.. parts, Rx(band: FrequencyBand.Band900MHz).X()], cruiseSpeedKmh: 50, powerModel: PowerModel.Preset); // 82 km > 20.5 km

        // Assert
        batteryOnly.LimitingFactor.Should().Be(RangeLimit.Battery);
        control.LimitingFactor.Should().Be(RangeLimit.ControlLink);
        video.LimitingFactor.Should().Be(RangeLimit.VideoLink);
        longLink.LimitingFactor.Should().Be(RangeLimit.Battery);
    }

    [Fact]
    public void Estimate_NoBatteryRadius_HasNoLimitingFactor()
    {
        // Arrange
        PartQty[] parts = [Airframe(weight: 500).X(), Rx(band: FrequencyBand.Band2_4GHz).X()];

        // Act
        var estimate = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 50);

        // Assert
        estimate.RadiusKm.Should().BeNull();
        estimate.ControlRangeKm.Should().NotBeNull();
        estimate.LimitingFactor.Should().BeNull();
    }

    [Fact]
    public void Estimate_NegativeWindOrNonPositiveTransmitterPower_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X() };

        // Act
        var wind = () => BuildEstimator.Estimate(parts, windKmh: -1);
        var power = () => BuildEstimator.Estimate(parts, controlTxPowerMw: 0);

        // Assert
        wind.Should().Throw<ArgumentOutOfRangeException>();
        power.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Estimate_ThinAir_RaisesStallSpeedAndReportsDensity()
    {
        // Arrange
        // 25 °C at 500 m: ρ = 1.115; stall scales with sqrt(1.225 / 1.115) = 1.048
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X() };

        // Act
        var standard = BuildEstimator.Estimate(parts);
        var hotAndHigh = BuildEstimator.Estimate(parts, temperatureC: 25, altitudeM: 500);

        // Assert
        standard.AirDensityKgM3.Should().Be(AeroModel.AirDensity);
        standard.Assumptions.Should().NotContain(a => a.Contains("Air density"));
        hotAndHigh.AirDensityKgM3.Should().BeApproximately(1.115, 0.001);
        hotAndHigh.StallSpeedKmh.Should().BeApproximately(standard.StallSpeedKmh!.Value * 1.048, 0.05);
        hotAndHigh.Assumptions.Should().Contain(a => a.Contains("Air density 1.115") && a.Contains("25 °C") && a.Contains("500 m"));
    }

    [Fact]
    public void Estimate_MissionPresetsGuideWorkedExample_MatchesCode()
    {
        // Arrange
        // data/guides/mission-presets.md: 860 g Nano Talon-like build, 23 dm², 860 mm, 4S Li-ion 8000 mAh, LongRange preset
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 360).X() };

        // Act
        var calm = BuildEstimator.Estimate(parts);
        var windy = BuildEstimator.Estimate(parts, windKmh: 20);

        // Assert
        calm.StallSpeedKmh.Should().BeApproximately(27.9, 0.1);
        calm.CruiseSpeedKmh.Should().BeApproximately(39.0, 0.1);
        calm.LiftToDrag.Should().BeApproximately(5.12, 0.02);
        calm.RequiredPowerW.Should().BeApproximately(35.7, 0.2);
        calm.EnergyWh.Should().BeApproximately(115.2, 0.01);
        calm.FlightTimeMin.Should().BeApproximately(155, 1);
        calm.RangeKm.Should().BeApproximately(100.7, 0.5);
        calm.RadiusKm.Should().BeApproximately(40.3, 0.2);
        windy.RadiusKm.Should().BeApproximately(29.7, 0.2);
        calm.Assumptions.Should().Contain(a => a.Contains("optimistic"));
    }
}
