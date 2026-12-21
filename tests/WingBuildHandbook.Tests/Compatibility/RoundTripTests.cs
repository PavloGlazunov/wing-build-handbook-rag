using FluentAssertions;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Tests.Compatibility;

public class RoundTripTests
{
    [Fact]
    public void RadiusKm_NoWind_ReturnsHalfTheUsableDistance()
    {
        // Arrange
        // 1 h of flight, 20 % reserve → 0.8 h; at 50 km/h that is 40 km, so 20 km out and back
        // Act
        var radius = RoundTrip.RadiusKm(enduranceH: 1, airspeedKmh: 50, windKmh: 0, reserveFraction: 0.2);

        // Assert
        radius.Should().BeApproximately(20, 1e-9);
    }

    [Fact]
    public void RadiusKm_WithWind_ShortensRadiusBecauseHeadwindLegCostsMoreThanTailwindLegSaves()
    {
        // Arrange
        // t = 0.8 h, V = 50, w = 20: legs at 30 and 70 km/h → r = 0.8 / (1/30 + 1/70) = 16.8 km
        // Act
        var radius = RoundTrip.RadiusKm(1, 50, 20, 0.2);

        // Assert
        radius.Should().BeApproximately(16.8, 1e-9);
    }

    [Fact]
    public void RadiusKm_HeadwindAtOrAboveAirspeed_ReturnsNull()
    {
        // Arrange
        // Act
        var atAirspeed = RoundTrip.RadiusKm(1, 50, 50, 0.2);
        var aboveAirspeed = RoundTrip.RadiusKm(1, 50, 70, 0.2);

        // Assert
        atAirspeed.Should().BeNull();
        aboveAirspeed.Should().BeNull();
    }

    [Fact]
    public void RadiusKm_LargerReserve_ScalesRadiusDown()
    {
        // Arrange
        // Act
        var radius = RoundTrip.RadiusKm(1, 50, 0, 0.5);

        // Assert
        radius.Should().BeApproximately(12.5, 1e-9);
    }

    [Theory]
    [InlineData(0, 50, 0, 0.2)]
    [InlineData(1, 0, 0, 0.2)]
    [InlineData(1, 50, -5, 0.2)]
    [InlineData(1, 50, 0, 1.0)]
    [InlineData(1, 50, 0, -0.1)]
    public void RadiusKm_InvalidInput_ThrowsArgumentOutOfRangeException(double hours, double airspeed, double wind, double reserve)
    {
        // Arrange
        // Act
        var act = () => RoundTrip.RadiusKm(hours, airspeed, wind, reserve);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
