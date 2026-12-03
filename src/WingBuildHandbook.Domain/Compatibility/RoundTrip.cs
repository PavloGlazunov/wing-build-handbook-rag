namespace WingBuildHandbook.Domain.Compatibility;

public static class RoundTrip
{
    public const double DefaultReserveFraction = 0.2;

    /// <summary>
    /// Farthest distance from which the aircraft can still fly back: flies out against the wind and returns with it,
    /// keeping <paramref name="reserveFraction"/> of the endurance unused. Null when the headwind is at or above the
    /// airspeed, because the aircraft then cannot make progress.
    /// </summary>
    public static double? RadiusKm(double enduranceH, double airspeedKmh, double windKmh, double reserveFraction)
    {
        if (enduranceH <= 0) throw new ArgumentOutOfRangeException(nameof(enduranceH), enduranceH, "must be positive");
        if (airspeedKmh <= 0) throw new ArgumentOutOfRangeException(nameof(airspeedKmh), airspeedKmh, "must be positive");
        if (windKmh < 0) throw new ArgumentOutOfRangeException(nameof(windKmh), windKmh, "must not be negative");
        if (reserveFraction is < 0 or >= 1) throw new ArgumentOutOfRangeException(nameof(reserveFraction), reserveFraction, "must be in [0, 1)");

        if (windKmh >= airspeedKmh) return null;
        var usableH = enduranceH * (1 - reserveFraction);
        return usableH / (1 / (airspeedKmh - windKmh) + 1 / (airspeedKmh + windKmh));
    }
}
