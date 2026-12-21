namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>Conversions between the units of the catalog (g, mm, dm², km/h) and the SI units the physics uses.</summary>
public static class Units
{
    private const double KmhPerMs = 3.6;

    public static double KmhToMs(double kmh) => kmh / KmhPerMs;

    public static double MsToKmh(double ms) => ms * KmhPerMs;

    public static double GramsToKg(double grams) => grams / 1000.0;

    public static double KgToGrams(double kg) => kg * 1000;

    public static double MmToM(double mm) => mm / 1000.0;

    public static double Dm2ToM2(double dm2) => dm2 / 100.0;

    public static double M2ToDm2(double m2) => m2 * 100;
}
