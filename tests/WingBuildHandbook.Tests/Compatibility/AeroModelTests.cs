using FluentAssertions;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Tests.Compatibility;

public class AeroModelTests
{
    // 1 kg, 15 m/s, 0.25 m² wing, 1 m span (aspect ratio 4), CD0 0.05, Oswald 0.8:
    // CL = 2·9.81 / (1.225·15²·0.25) = 0.2847; CD = 0.05 + CL² / (π·0.8·4) = 0.05807
    // drag = ½·ρ·V²·S·CD = 2.0 N; power = drag · V = 30 W; L/D = 4.90
    private static AeroPoint Reference() => AeroModel.Cruise(massKg: 1, speedMs: 15, wingspanM: 1.0, wingAreaM2: 0.25, cd0: 0.05, oswald: 0.8);

    [Fact]
    public void LiftCoefficient_GivenSpeed_BalancesWeight()
    {
        // Arrange
        // Act
        var cl = AeroModel.LiftCoefficient(massKg: 1, speedMs: 15, wingAreaM2: 0.25);

        // Assert
        cl.Should().BeApproximately(0.2847, 0.0005);
    }

    [Fact]
    public void AspectRatio_SpanAndArea_ReturnsSpanSquaredOverArea()
    {
        // Arrange
        // Act
        var aspectRatio = AeroModel.AspectRatio(wingspanM: 1.0, wingAreaM2: 0.25);

        // Assert
        aspectRatio.Should().Be(4);
    }

    [Fact]
    public void DragCoefficient_WithInducedDrag_AddsInducedToParasiticDrag()
    {
        // Arrange
        // Act
        var cd = AeroModel.DragCoefficient(cl: 0.2847, cd0: 0.05, aspectRatio: 4, oswald: 0.8);

        // Assert
        cd.Should().BeApproximately(0.05807, 0.00005);
    }

    [Fact]
    public void Cruise_ReferenceAirframe_MatchesHandCalculation()
    {
        // Arrange
        // Act
        var point = Reference();

        // Assert
        point.Cl.Should().BeApproximately(0.2847, 0.0005);
        point.Cd.Should().BeApproximately(0.05807, 0.0001);
        point.DragN.Should().BeApproximately(2.0, 0.01);
        point.AeroPowerW.Should().BeApproximately(30.0, 0.1);
        point.LiftToDrag.Should().BeApproximately(4.90, 0.01);
    }

    [Fact]
    public void Cruise_ReferenceAirframe_PowerIsDragTimesSpeed()
    {
        // Arrange
        // Act
        var point = Reference();

        // Assert
        point.AeroPowerW.Should().BeApproximately(point.DragN * 15, 1e-9);
    }

    [Fact]
    public void Cruise_SlimmerWingOfEqualArea_PaysMoreInducedDrag()
    {
        // Arrange
        // Act
        var slim = AeroModel.Cruise(1, 15, wingspanM: 0.5, wingAreaM2: 0.25, cd0: 0.05, oswald: 0.8);

        // Assert
        slim.AeroPowerW.Should().BeGreaterThan(Reference().AeroPowerW);
    }

    [Fact]
    public void StallSpeedMs_WeightWingAreaAndAirDensity_FollowsStallFormula()
    {
        // Arrange
        // 4.5 kg, 0.60 m², Cl 1.0, ρ 1.115: sqrt(2·4.5·9.81 / (1.115·0.60·1.0)) = 11.49 m/s
        // Act
        var stallSpeed = AeroModel.StallSpeedMs(massKg: 4.5, wingAreaM2: 0.60, clMax: 1.0, airDensity: 1.115);

        // Assert
        stallSpeed.Should().BeApproximately(11.49, 0.01);
    }

    [Fact]
    public void WingAreaForStallM2_StallSpeedGiven_SolvesStallFormulaForArea()
    {
        // Arrange
        // 1.2 kg, 10 m/s, Cl 1.0, sea level: 2·1.2·9.81 / (1.225·10²·1.0) = 0.192 m²
        // Act
        var area = AeroModel.WingAreaForStallM2(massKg: 1.2, stallSpeedMs: 10, clMax: 1.0);

        // Assert
        area.Should().BeApproximately(0.192, 0.001);
        AeroModel.StallSpeedMs(1.2, area, 1.0).Should().BeApproximately(10, 1e-9);
    }

    [Fact]
    public void Cruise_ThinnerAir_NeedsHigherLiftCoefficientAtSameSpeed()
    {
        // Arrange
        // Act
        var thin = AeroModel.Cruise(1, 15, 1.0, 0.25, 0.05, 0.8, airDensity: 1.0);

        // Assert
        thin.Cl.Should().BeApproximately(0.2847 * 1.225, 0.0005);
        AeroModel.LiftCoefficient(1, 15, 0.25, airDensity: 1.0).Should().BeApproximately(thin.Cl, 1e-12);
    }

    [Theory]
    [InlineData(0, 15, 1.0, 0.25)]
    [InlineData(1, 0, 1.0, 0.25)]
    [InlineData(1, 15, 0, 0.25)]
    [InlineData(1, 15, 1.0, 0)]
    public void Cruise_NonPositiveInput_ThrowsArgumentOutOfRangeException(double mass, double speed, double span, double area)
    {
        // Arrange
        // Act
        var act = () => AeroModel.Cruise(mass, speed, span, area, 0.05, 0.8);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
