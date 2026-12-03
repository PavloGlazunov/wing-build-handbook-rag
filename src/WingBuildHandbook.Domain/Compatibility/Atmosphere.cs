namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>
/// Air density from temperature and altitude: standard-atmosphere pressure at the altitude, then the ideal gas law.
/// Hot or high air is thinner, which raises stall speed and lowers propeller thrust.
/// </summary>
public static class Atmosphere
{
    private const double SeaLevelPressurePa = 101325;
    private const double SeaLevelTemperatureK = 288.15;
    private const double LapseRateKPerM = 0.0065;
    private const double GasConstantAir = 287.05;
    private const double KelvinOffset = 273.15;

    /// <summary>The pressure formula holds in the troposphere only.</summary>
    private const double MinAltitudeM = -500, MaxAltitudeM = 11000;
    private const double MinTemperatureC = -60, MaxTemperatureC = 60;

    public static double PressurePa(double altitudeM)
    {
        if (altitudeM is < MinAltitudeM or > MaxAltitudeM)
            throw new ArgumentOutOfRangeException(nameof(altitudeM), altitudeM, $"must be between {MinAltitudeM} and {MaxAltitudeM} m");
        return SeaLevelPressurePa * Math.Pow(1 - LapseRateKPerM * altitudeM / SeaLevelTemperatureK, 5.255);
    }

    /// <summary>
    /// Density in kg/m³. With neither argument it is the sea-level standard <see cref="AeroModel.AirDensity"/>;
    /// an altitude without a temperature uses the standard temperature at that altitude.
    /// </summary>
    public static double Density(double? temperatureC = null, double? altitudeM = null)
    {
        if (temperatureC is null && altitudeM is null) return AeroModel.AirDensity;
        if (temperatureC is < MinTemperatureC or > MaxTemperatureC)
            throw new ArgumentOutOfRangeException(nameof(temperatureC), temperatureC, $"must be between {MinTemperatureC} and {MaxTemperatureC} °C");

        var altitude = altitudeM ?? 0;
        var pressure = PressurePa(altitude);
        var temperatureK = temperatureC is { } t ? t + KelvinOffset : SeaLevelTemperatureK - LapseRateKPerM * altitude;
        return pressure / (GasConstantAir * temperatureK);
    }

    /// <summary>Assumption line for an estimate; null when the sea-level standard density was used.</summary>
    public static string? Describe(double density, double? temperatureC, double? altitudeM)
    {
        if (temperatureC is null && altitudeM is null) return null;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var temperature = temperatureC is { } t ? $"{t.ToString("0.#", ci)} °C" : "standard temperature";
        return $"Air density {density.ToString("0.000", ci)} kg/m³ for {temperature} at {(altitudeM ?? 0).ToString("0", ci)} m " +
               $"(sea-level standard is {AeroModel.AirDensity.ToString("0.000", ci)})";
    }
}
