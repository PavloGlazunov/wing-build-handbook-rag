using FluentAssertions;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Tests.Compatibility;

public class AtmosphereTests
{
    [Fact]
    public void Without_temperature_and_altitude_the_sea_level_standard_density_is_used() =>
        Atmosphere.Density().Should().Be(AeroModel.AirDensity);

    [Fact]
    public void Standard_day_at_sea_level_gives_the_standard_density() =>
        Atmosphere.Density(temperatureC: 15, altitudeM: 0).Should().BeApproximately(1.225, 0.001);

    [Fact]
    public void Hot_and_high_air_is_thinner()
    {
        // 500 m: P = 101325 · (1 − 0.0065·500 / 288.15)^5.255 = 95461 Pa; 25 °C: ρ = 95461 / (287.05 · 298.15) = 1.115
        Atmosphere.PressurePa(500).Should().BeApproximately(95461, 20);
        Atmosphere.Density(temperatureC: 25, altitudeM: 500).Should().BeApproximately(1.115, 0.001);
    }

    [Fact]
    public void Altitude_alone_uses_the_standard_temperature_at_that_altitude()
    {
        // 1000 m: 8.5 °C, 89875 Pa → 1.112 kg/m³
        Atmosphere.Density(altitudeM: 1000).Should().BeApproximately(1.112, 0.002);
    }

    [Fact]
    public void Temperature_alone_is_taken_at_sea_level()
    {
        // 101325 / (287.05 · 308.15) = 1.1455
        Atmosphere.Density(temperatureC: 35).Should().BeApproximately(1.1455, 0.001);
    }

    [Theory]
    [InlineData(-300.0, 0.0)]
    [InlineData(15.0, 20000.0)]
    [InlineData(15.0, -1000.0)]
    public void Values_outside_the_model_are_rejected(double temperatureC, double altitudeM)
    {
        var act = () => Atmosphere.Density(temperatureC, altitudeM);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
