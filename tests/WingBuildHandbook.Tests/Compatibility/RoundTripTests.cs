using FluentAssertions;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Tests.Compatibility;

public class RoundTripTests
{
    [Fact]
    public void Without_wind_the_radius_is_half_the_usable_distance()
    {
        // 1 h of flight, 20 % reserve → 0.8 h; at 50 km/h that is 40 km, so 20 km out and back
        RoundTrip.RadiusKm(enduranceH: 1, airspeedKmh: 50, windKmh: 0, reserveFraction: 0.2).Should().BeApproximately(20, 1e-9);
    }

    [Fact]
    public void Wind_shortens_the_radius_because_the_headwind_leg_costs_more_than_the_tailwind_leg_saves()
    {
        // t = 0.8 h, V = 50, w = 20: legs at 30 and 70 km/h → r = 0.8 / (1/30 + 1/70) = 16.8 km
        RoundTrip.RadiusKm(1, 50, 20, 0.2).Should().BeApproximately(16.8, 1e-9);
    }

    [Fact]
    public void Headwind_at_or_above_airspeed_means_no_return_is_possible()
    {
        RoundTrip.RadiusKm(1, 50, 50, 0.2).Should().BeNull();
        RoundTrip.RadiusKm(1, 50, 70, 0.2).Should().BeNull();
    }

    [Fact]
    public void Reserve_scales_the_radius_down()
    {
        RoundTrip.RadiusKm(1, 50, 0, 0.5).Should().BeApproximately(12.5, 1e-9);
    }

    [Theory]
    [InlineData(0, 50, 0, 0.2)]
    [InlineData(1, 0, 0, 0.2)]
    [InlineData(1, 50, -5, 0.2)]
    [InlineData(1, 50, 0, 1.0)]
    [InlineData(1, 50, 0, -0.1)]
    public void Invalid_inputs_are_rejected(double hours, double airspeed, double wind, double reserve)
    {
        var act = () => RoundTrip.RadiusKm(hours, airspeed, wind, reserve);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
