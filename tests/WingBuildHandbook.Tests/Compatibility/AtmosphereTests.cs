using FluentAssertions;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Tests.Compatibility;

public class AtmosphereTests
{
    [Fact]
    public void Density_NoTemperatureAndNoAltitude_ReturnsSeaLevelStandardDensity()
    {
        // Arrange
        // Act
        var density = Atmosphere.Density();

        // Assert
        density.Should().Be(AeroModel.AirDensity);
    }

    [Fact]
    public void Density_StandardDayAtSeaLevel_ReturnsStandardDensity()
    {
        // Arrange
        // Act
        var density = Atmosphere.Density(temperatureC: 15, altitudeM: 0);

        // Assert
        density.Should().BeApproximately(1.225, 0.001);
    }

    [Fact]
    public void Density_HotAndHighAir_IsThinner()
    {
        // Arrange
        // 500 m: P = 101325 · (1 − 0.0065·500 / 288.15)^5.255 = 95461 Pa; 25 °C: ρ = 95461 / (287.05 · 298.15) = 1.115
        // Act
        var pressure = Atmosphere.PressurePa(500);
        var density = Atmosphere.Density(temperatureC: 25, altitudeM: 500);

        // Assert
        pressure.Should().BeApproximately(95461, 20);
        density.Should().BeApproximately(1.115, 0.001);
    }

    [Fact]
    public void Density_AltitudeOnly_UsesStandardTemperatureAtThatAltitude()
    {
        // Arrange
        // 1000 m: 8.5 °C, 89875 Pa → 1.112 kg/m³
        // Act
        var density = Atmosphere.Density(altitudeM: 1000);

        // Assert
        density.Should().BeApproximately(1.112, 0.002);
    }

    [Fact]
    public void Density_TemperatureOnly_IsTakenAtSeaLevel()
    {
        // Arrange
        // 101325 / (287.05 · 308.15) = 1.1455
        // Act
        var density = Atmosphere.Density(temperatureC: 35);

        // Assert
        density.Should().BeApproximately(1.1455, 0.001);
    }

    [Theory]
    [InlineData(-300.0, 0.0)]
    [InlineData(15.0, 20000.0)]
    [InlineData(15.0, -1000.0)]
    public void Density_ValuesOutsideModel_ThrowsArgumentOutOfRangeException(double temperatureC, double altitudeM)
    {
        // Arrange
        // Act
        var act = () => Atmosphere.Density(temperatureC, altitudeM);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
