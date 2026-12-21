using FluentAssertions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Tests.Compatibility;

public class PropulsionSizingRendererTests
{
    // The worked example of data/guides/propulsion-sizing.md.
    private static readonly PropulsionRequest Wing = new(AuwG: 4500, WingAreaDm2: 60, WingspanMm: 1750, Cl: 1.0, Cells: 8, CellV: 3.7,
        MotorCount: 2, Preset: MissionPreset.Sport, FlightTimeMin: 6, TemperatureC: 25, AltitudeM: 500);

    [Fact]
    public void ToMarkdown_KnownFigures_SummaryTableListsRoundedFigures()
    {
        // Arrange
        var sizing = PropulsionSizer.Size(Wing);

        // Act
        var markdown = sizing.ToMarkdown();

        // Assert
        markdown.Should().StartWith("**Propulsion sizing**: AUW 4500 g, 2 motors, Sport preset");
        markdown.Should().Contain("| Air density | 1.115 kg/m³ |");
        markdown.Should().Contain("| Wing area | 60 dm² |");
        markdown.Should().Contain("| Wing loading | 75 g/dm² |");
        markdown.Should().Contain("| Aspect ratio | 5.1 |");
        markdown.Should().Contain("| Stall speed | 41.3 km/h |"); // 11.486 m/s = 41.35 km/h
        markdown.Should().Contain("| Flight speed | 82.7 km/h |");
        markdown.Should().Contain("| Pitch speed | 103.4 km/h |");
        markdown.Should().Contain("| Static thrust | 3600 g (1800 g per motor) |");
        markdown.Should().Contain("| Average current | 30.4 A |");
        markdown.Should().Contain("| Battery for 6 min | 3800 mAh |");
        markdown.Should().NotContain("wanted stall speed");
    }

    [Fact]
    public void ToMarkdown_PropellerOptions_PropellerTableHasOneRowPerOption()
    {
        // Arrange
        var sizing = PropulsionSizer.Size(Wing);

        // Act
        var markdown = sizing.ToMarkdown();

        // Assert
        markdown.Should().Contain("**Propeller options** (per motor, full throttle)");
        markdown.Should().Contain("| Propeller | RPM | Motor KV | Power | Current | ESC |");
        markdown.Should().Contain("| 10x6 |").And.Contain("| 11x7 |").And.Contain("| 13x10 |");
        markdown.Should().Contain("| 12x8.5 | 8130 | 335 | 603 W | 20.4 A | ≥ 26 A |");
    }

    [Fact]
    public void ToMarkdown_UnknownCellCount_ShowsNotAvailableInsteadOfNumber()
    {
        // Arrange
        var sizing = PropulsionSizer.Size(Wing with { Cells = null });

        // Act
        var markdown = sizing.ToMarkdown();

        // Assert
        markdown.Should().Contain("| 12x8.5 | 8130 | n/a | 603 W | n/a | n/a |");
        markdown.Should().NotContain("Average current").And.NotContain("Battery for");
    }

    [Fact]
    public void ToMarkdown_NoPropOptionsAndOneMotor_OmitsPropellerTableAndPerMotorFigure()
    {
        // Arrange
        var sizing = PropulsionSizer.Size(new PropulsionRequest(AuwG: 1000, Cells: 4));

        // Act
        var markdown = sizing.ToMarkdown();

        // Assert
        markdown.Should().StartWith("**Propulsion sizing**: AUW 1000 g, 1 motor, LongRange preset");
        markdown.Should().Contain("| Static thrust | 350 g |");
        markdown.Should().NotContain("Propeller options").And.NotContain("Stall speed").And.NotContain("Existing motor");
    }

    [Fact]
    public void ToMarkdown_WantedStallSpeed_AddsRequiredAreaAndWhetherWingIsEnough()
    {
        // Arrange
        var sizing = PropulsionSizer.Size(new PropulsionRequest(AuwG: 1200, WingAreaDm2: 15, TargetStallKmh: 36));

        // Act
        var markdown = sizing.ToMarkdown();

        // Assert
        markdown.Should().Contain("| Wing area for the wanted stall speed | 19.2 dm² |");
        markdown.Should().Contain("| Wing is large enough | no |");
    }

    [Fact]
    public void ToMarkdown_ExistingMotor_ShowsFiguresNextToVerdicts()
    {
        // Arrange
        var motor = new ExistingMotor("X2216 880KV", Kv: 880, PropDiameterIn: 10, PropPitchIn: 4.7, MaxCurrentA: 20, MaxThrustG: 1650);
        var sizing = PropulsionSizer.Size(new PropulsionRequest(AuwG: 3000, WingAreaDm2: 23, Cells: 4, CellV: 3.7, Preset: MissionPreset.Sport, Motor: motor));

        // Act
        var markdown = sizing.ToMarkdown();

        // Assert
        markdown.Should().Contain("**Existing motor**: X2216 880KV (per motor, full throttle)");
        markdown.Should().Contain("| RPM | 10680 | |");
        markdown.Should().Contain("| Static thrust | 1647 g (datasheet 1650 g) | Insufficient |");
        markdown.Should().Contain("| Pitch speed | 76.5 km/h | Insufficient |");
        markdown.Should().Contain("| Power | 401 W | |");
        markdown.Should().Contain("| Current | 27.1 A | over the motor's limit |");
    }

    [Fact]
    public void Rounded_WorkedExample_KeepsTextAndTrimsNumbers()
    {
        // Arrange
        var sizing = PropulsionSizer.Size(Wing);

        // Act
        var rounded = sizing.Rounded();

        // Assert
        rounded.Assumptions.Should().Equal(sizing.Assumptions);
        rounded.VerificationHint.Should().Be(sizing.VerificationHint);
        rounded.StallSpeedKmh.Should().Be(41.3);
        rounded.AirDensityKgM3.Should().Be(1.115);
        rounded.BatteryCapacityMah.Should().Be(3800);
        var twelve = rounded.PropOptions.Single(o => o.DiameterIn == 12);
        twelve.Rpm.Should().Be(8130);
        twelve.MotorKv.Should().Be(335);
        twelve.EscRatingA.Should().Be(26); // 25.5 A rounded up
        sizing.PropOptions.Single(o => o.DiameterIn == 12).Rpm.Should().NotBe(8130); // the engine's figure is untouched
    }
}
