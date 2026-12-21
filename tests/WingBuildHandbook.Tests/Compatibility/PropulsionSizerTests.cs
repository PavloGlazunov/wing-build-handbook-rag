using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using WingBuildHandbook.Tests.Catalog;

namespace WingBuildHandbook.Tests.Compatibility;

/// <summary>Expected values were computed by hand from the formulas in data/guides/propulsion-sizing.md.</summary>
public class PropulsionSizerTests
{
    // The guide's worked example: 4.5 kg wing, 60 dm², 1750 mm span, 8S LiPo, two motors, Sport preset, 25 °C at 500 m.
    // ρ = 1.115; stall = 11.486 m/s = 41.35 km/h; flight speed = 2.0 × stall = 82.7 km/h; pitch speed = 103.4 km/h = 28.72 m/s;
    // thrust = 0.8 × 4500 = 3600 g, 1800 g = 17.66 N per motor.
    private static readonly PropulsionRequest Wing = new(AuwG: 4500, WingAreaDm2: 60, WingspanMm: 1750, Cl: 1.0, Cells: 8, CellV: 3.7,
        MotorCount: 2, Preset: MissionPreset.Sport, TemperatureC: 25, AltitudeM: 500);

    [Fact]
    public void RpmForPitchSpeed_PitchSpeedOnTenInchPitch_ReturnsRpmAndKvReachingItUnderLoad()
    {
        // Arrange
        // 34.7 m/s on a 10 in pitch: 34.7 · 60 / 0.254 = 8197 rpm; on 8S (29.6 V): 8200 / (29.6 · 0.82) = 338 KV
        // Act
        var rpm = PropulsionSizer.RpmForPitchSpeed(pitchSpeedMs: 34.7, pitchIn: 10);
        var kv = PropulsionSizer.KvForRpm(rpm: 8200, packVoltage: 29.6);

        // Assert
        rpm.Should().BeApproximately(8197, 1);
        kv.Should().BeApproximately(338, 1);
    }

    [Fact]
    public void Size_WorkedExampleWing_ReturnsFiguresFromWeightAreaSpanAndAirDensity()
    {
        // Arrange
        var request = Wing;

        // Act
        var sizing = PropulsionSizer.Size(request);

        // Assert
        sizing.AirDensityKgM3.Should().BeApproximately(1.115, 0.001);
        sizing.StallSpeedKmh.Should().BeApproximately(41.35, 0.03);
        sizing.WingLoadingGdm2.Should().BeApproximately(75, 1e-9);
        sizing.AspectRatio.Should().BeApproximately(5.10, 0.01);
        sizing.RequiredWingAreaDm2.Should().BeNull();
        sizing.WingAreaSufficient.Should().BeNull();
        sizing.Assumptions.Should().Contain(a => a.Contains("Air density 1.115"));
    }

    [Fact]
    public void Size_WorkedExampleWing_TakesTargetsFromPresetAndSharesThrustBetweenMotors()
    {
        // Arrange
        var request = Wing;

        // Act
        var sizing = PropulsionSizer.Size(request);

        // Assert
        sizing.MissionPreset.Should().Be(MissionPreset.Sport);
        sizing.TargetSpeedKmh.Should().BeApproximately(82.7, 0.2);
        sizing.PitchSpeedKmh.Should().BeApproximately(103.4, 0.2);
        sizing.RequiredThrustG.Should().BeApproximately(3600, 1e-9);
        sizing.RequiredThrustPerMotorG.Should().BeApproximately(1800, 1e-9);
        sizing.Assumptions.Should().Contain(a => a.Contains("2 motors"));
    }

    [Fact]
    public void Size_WorkedExampleWing_ReturnsPropOptionsWithThrustAtPitchSpeedAndUsualPitchRatio()
    {
        // Arrange
        var request = Wing;

        // Act
        var sizing = PropulsionSizer.Size(request);

        // Assert
        sizing.PropOptions.Select(o => o.DiameterIn).Should().Equal(10, 11, 12, 13);
        sizing.PropOptions.Select(o => o.PitchIn).Should().Equal(6, 7, 8.5, 10);
        foreach (var option in sizing.PropOptions)
        {
            (option.PitchIn / option.DiameterIn).Should().BeInRange(0.4, 1.0);
            option.PitchSpeedKmh.Should().BeApproximately(103.4, 6); // pitch is rounded to half an inch
            option.StaticThrustG.Should().BeApproximately(1800, 1e-9);
            (PropulsionSizer.StaticThrustN(option.Rpm, option.DiameterIn, sizing.AirDensityKgM3) / AeroModel.Gravity * 1000).Should().BeApproximately(1800, 0.01);
        }
    }

    [Fact]
    public void Size_TwelveInchPropeller_MatchesHandCalculation()
    {
        // Arrange
        // D = 0.3048 m: n = sqrt(17.66 / (0.10 · 1.115 · D⁴)) = 135.4 rev/s = 8126 rpm; pitch = 28.72 / 135.4 / 0.0254 = 8.35 → 8.5 in;
        // KV = 8126 / (29.6 · 0.82) = 335; CP = 0.045 · (8.5 / 12) / 0.47 = 0.0678; shaft = CP · ρ · n³ · D⁵ = 494 W;
        // electrical = 494 / 0.82 = 603 W; current = 603 / 29.6 = 20.4 A; ESC = 1.25 × 20.4 = 25.5 A
        var request = Wing;

        // Act
        var option = PropulsionSizer.Size(request).PropOptions.Single(o => o.DiameterIn == 12);

        // Assert
        option.PitchIn.Should().Be(8.5);
        option.Rpm.Should().BeApproximately(8126, 30);
        option.MotorKv.Should().BeApproximately(335, 3);
        option.ShaftPowerW.Should().BeApproximately(494, 8);
        option.ElectricalPowerW.Should().BeApproximately(603, 10);
        option.MaxCurrentA.Should().BeApproximately(20.4, 0.4);
        option.EscRatingA.Should().BeApproximately(25.5, 0.5);
    }

    [Fact]
    public void Size_LargerPropeller_TurnsSlowerAndNeedsLessPowerForSameThrust()
    {
        // Arrange
        var request = Wing;

        // Act
        var options = PropulsionSizer.Size(request).PropOptions;

        // Assert
        options.Select(o => o.Rpm).Should().BeInDescendingOrder();
        options.First().ElectricalPowerW.Should().BeGreaterThan(options.Last().ElectricalPowerW * 0.99);
    }

    [Fact]
    public void Size_DiameterLimit_CapsOptions()
    {
        // Arrange
        var request = Wing with { MaxPropDiameterIn = 11 };

        // Act
        var sizing = PropulsionSizer.Size(request);

        // Assert
        sizing.PropOptions.Should().HaveCount(4);
        sizing.PropOptions.Should().OnlyContain(o => o.DiameterIn <= 11);
    }

    [Fact]
    public void Size_DiameterLimitNoPropellerCanMeet_ReportsLimit()
    {
        // Arrange
        var request = Wing with { MaxPropDiameterIn = 5 };

        // Act
        var sizing = PropulsionSizer.Size(request);

        // Assert
        sizing.PropOptions.Should().BeEmpty();
        sizing.Assumptions.Should().Contain(a => a.Contains("No standard propeller") && a.Contains("5 in"));
    }

    [Fact]
    public void Size_FlightTime_BatteryCapacityCoversFlightTimeAtPresetCruisePower()
    {
        // Arrange
        // Sport: 200 W/kg · 4.5 kg = 900 W; / 29.6 V = 30.4 A; 6 min: 30.4 · 0.1 h / 0.8 = 3.80 Ah
        var request = Wing with { FlightTimeMin = 6 };

        // Act
        var sizing = PropulsionSizer.Size(request);
        var withoutFlightTime = PropulsionSizer.Size(Wing);

        // Assert
        sizing.AverageCurrentA.Should().BeApproximately(30.4, 0.05);
        sizing.BatteryCapacityMah.Should().BeApproximately(3801, 5);
        withoutFlightTime.BatteryCapacityMah.Should().BeNull();
    }

    [Fact]
    public void Size_NoCellCount_ElectricalFiguresUnknownAndAssumptionsSaySo()
    {
        // Arrange
        var request = Wing with { Cells = null, FlightTimeMin = 6 };

        // Act
        var sizing = PropulsionSizer.Size(request);

        // Assert
        sizing.PropOptions.Should().NotBeEmpty();
        sizing.PropOptions.Should().OnlyContain(o => o.MotorKv == null && o.MaxCurrentA == null && o.EscRatingA == null);
        sizing.AverageCurrentA.Should().BeNull();
        sizing.BatteryCapacityMah.Should().BeNull();
        sizing.Assumptions.Should().Contain(a => a.Contains("Cell count unknown"));
    }

    [Fact]
    public void Size_WantedStallSpeed_ReturnsRequiredWingArea()
    {
        // Arrange
        // 1.2 kg, 36 km/h = 10 m/s, Cl 1.0, sea level: 0.192 m² = 19.2 dm²
        var request = new PropulsionRequest(AuwG: 1200, TargetStallKmh: 36);

        // Act
        var sizing = PropulsionSizer.Size(request);

        // Assert
        sizing.RequiredWingAreaDm2.Should().BeApproximately(19.2, 0.05);
        sizing.StallSpeedKmh.Should().Be(36);
        sizing.WingLoadingGdm2.Should().BeApproximately(62.4, 0.2);
        sizing.Assumptions.Should().Contain(a => a.Contains("Cl = 1.0"));
        sizing.Assumptions.Should().Contain(a => a.Contains("LongRange"));
    }

    [Fact]
    public void Size_WingSmallerThanWantedStallSpeedNeeds_IsFlagged()
    {
        // Arrange
        var smallRequest = new PropulsionRequest(AuwG: 1200, WingAreaDm2: 15, TargetStallKmh: 36);
        var largeRequest = new PropulsionRequest(AuwG: 1200, WingAreaDm2: 25, TargetStallKmh: 36);

        // Act
        var small = PropulsionSizer.Size(smallRequest);
        var large = PropulsionSizer.Size(largeRequest);

        // Assert
        small.WingAreaSufficient.Should().BeFalse();
        small.StallSpeedKmh.Should().BeGreaterThan(36);
        large.WingAreaSufficient.Should().BeTrue();
    }

    [Fact]
    public void Size_NoWingData_OnlyThrustIsKnown()
    {
        // Arrange
        var request = new PropulsionRequest(AuwG: 1000, Cells: 4);

        // Act
        var sizing = PropulsionSizer.Size(request);

        // Assert
        sizing.StallSpeedKmh.Should().BeNull();
        sizing.PitchSpeedKmh.Should().BeNull();
        sizing.PropOptions.Should().BeEmpty();
        sizing.RequiredThrustG.Should().BeApproximately(350, 1e-9);
        sizing.Assumptions.Should().Contain(a => a.Contains("pitch speed unknown"));
    }

    [Fact]
    public void Size_ExistingMotor_IsCheckedAtFullThrottle()
    {
        // Arrange
        // 880 KV on 4S LiPo (14.8 V) with a 10x4.7: rpm = 0.82 · 880 · 14.8 = 10680; thrust = 0.10 · 1.225 · 178² · 0.254⁴ = 16.15 N = 1647 g;
        // shaft = 0.045 · 1.225 · 178³ · 0.254⁵ = 329 W; electrical 401 W; 27.1 A; pitch speed = 178 · 4.7 · 0.0254 · 3.6 = 76.5 km/h
        var motor = new ExistingMotor("Motor", Kv: 880, PropDiameterIn: 10, PropPitchIn: 4.7, MaxCurrentA: 32, MaxThrustG: 1650);

        // Act
        var sizing = PropulsionSizer.Size(new PropulsionRequest(AuwG: 1000, WingAreaDm2: 23, Cells: 4, CellV: 3.7, Motor: motor));

        // Assert
        var check = sizing.ExistingMotor!;
        check.LoadedRpm.Should().BeApproximately(10680, 5);
        check.StaticThrustG.Should().BeApproximately(1647, 5);
        check.ElectricalPowerW.Should().BeApproximately(401, 3);
        check.MaxCurrentA.Should().BeApproximately(27.1, 0.2);
        check.PitchSpeedKmh.Should().BeApproximately(76.5, 0.3);
        check.DatasheetThrustG.Should().Be(1650);
        check.Thrust.Should().Be(MotorCheck.Ok);       // 350 g needed
        check.PitchSpeed.Should().Be(MotorCheck.Ok);   // stall 30.1 km/h → 75.2 km/h needed
        check.CurrentWithinMotorLimit.Should().BeTrue();
    }

    [Fact]
    public void Size_WeakOrOverloadedExistingMotor_ReturnsMatchingVerdicts()
    {
        // Arrange
        var motor = new ExistingMotor("Motor", Kv: 880, PropDiameterIn: 10, PropPitchIn: 4.7, MaxCurrentA: 20, MaxThrustG: null);

        // Act
        var sizing = PropulsionSizer.Size(new PropulsionRequest(AuwG: 3000, WingAreaDm2: 23, Cells: 4, CellV: 3.7, Preset: MissionPreset.Sport, Motor: motor));

        // Assert
        sizing.ExistingMotor!.Thrust.Should().Be(MotorCheck.Insufficient); // 1647 g of 2400 g
        sizing.ExistingMotor.PitchSpeed.Should().Be(MotorCheck.Insufficient);
        sizing.ExistingMotor.CurrentWithinMotorLimit.Should().BeFalse();
    }

    [Fact]
    public void Size_ExistingMotorWithoutKvOrPropeller_IsNotCheckedAndAssumptionsSaySo()
    {
        // Arrange
        var motor = new ExistingMotor("Mystery motor", Kv: null, PropDiameterIn: 10, PropPitchIn: 4.7, MaxCurrentA: null, MaxThrustG: null);

        // Act
        var sizing = PropulsionSizer.Size(new PropulsionRequest(AuwG: 1000, WingAreaDm2: 23, Cells: 4, Motor: motor));

        // Assert
        sizing.ExistingMotor.Should().BeNull();
        sizing.Assumptions.Should().Contain(a => a.Contains("Mystery motor") && a.Contains("not checked"));
    }

    [Fact]
    public void Size_WorkedExampleWing_AssumptionsAndHintPointToMakerRecommendationAndPropellerCalculator()
    {
        // Arrange
        var request = Wing;

        // Act
        var sizing = PropulsionSizer.Size(request);

        // Assert
        sizing.Assumptions.Should().Contain(a => a.Contains("airframe maker"));
        sizing.Assumptions.Should().Contain(a => a.Contains("thrust coefficient 0.10"));
        sizing.VerificationHint.Should().Contain("propeller calculator").And.Contain("4500 g").And.Contain("8S");
    }

    [Theory]
    [InlineData(0.0, 1)]
    [InlineData(-5.0, 1)]
    [InlineData(1000.0, 0)]
    public void Size_NonPositiveWeightOrNoMotor_ThrowsArgumentOutOfRangeException(double auwG, int motors)
    {
        // Arrange
        var request = new PropulsionRequest(AuwG: auwG, MotorCount: motors);

        // Act
        var act = () => PropulsionSizer.Size(request);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Size_RepoCatalogMotor_ReproducesDatasheetThrustAndPower()
    {
        // Arrange
        // SunnySky X2216 880KV: the maker's table gives 1650 g at 27.2 A / 403 W for an APC 10x4.7 on 14.8 V.
        var dir = RepoCatalogTests.FindRepoDataDir();
        if (dir is null) return; // running outside the repo checkout
        var m = CatalogStore.Load(dir).Get("sunnysky-x2216-880kv")!;

        // Act
        var sizing = PropulsionSizer.Size(new PropulsionRequest(AuwG: 1000, WingAreaDm2: 23, Cells: 4, CellV: 3.7,
            Motor: new ExistingMotor(m.Name, m.Kv, m.PropDiameterIn, m.PropPitchIn, m.MaxCurrentA, m.MaxThrustG)));

        // Assert
        sizing.ExistingMotor!.StaticThrustG.Should().BeApproximately(1650, 50);
        sizing.ExistingMotor.ElectricalPowerW.Should().BeApproximately(403, 15);
        sizing.ExistingMotor.MaxCurrentA.Should().BeApproximately(27.2, 1.0);
    }
}
