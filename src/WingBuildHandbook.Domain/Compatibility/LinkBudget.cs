using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>
/// Free-space link budget (Friis). The result is an upper bound for an unobstructed line of sight with clear Fresnel
/// zones; terrain, trees and antenna orientation only make it shorter, which is why a fade margin is subtracted.
/// </summary>
public static class LinkBudget
{
    public const double DefaultFadeMarginDb = 10;
    public const double DefaultAntennaGainDbi = 2;

    /// <summary>Free-space loss constant for distance in km and frequency in MHz: 20·log10(d) + 20·log10(f) + 32.44.</summary>
    private const double FreeSpaceConstantDb = 32.44;

    public static double MaxRangeKm(double txPowerMw, double txGainDbi, double rxGainDbi, double sensitivityDbm, double frequencyMhz, double fadeMarginDb)
    {
        if (txPowerMw <= 0) throw new ArgumentOutOfRangeException(nameof(txPowerMw), txPowerMw, "must be positive");
        if (frequencyMhz <= 0) throw new ArgumentOutOfRangeException(nameof(frequencyMhz), frequencyMhz, "must be positive");

        var budgetDb = 10 * Math.Log10(txPowerMw) + txGainDbi + rxGainDbi - fadeMarginDb - sensitivityDbm;
        return Math.Pow(10, (budgetDb - FreeSpaceConstantDb - 20 * Math.Log10(frequencyMhz)) / 20);
    }

    public static double FrequencyMhz(FrequencyBand band) => band switch
    {
        FrequencyBand.Band900MHz => 915,
        FrequencyBand.Band2_4GHz => 2440,
        FrequencyBand.Band5_8GHz => 5800,
        FrequencyBand.Band1_3GHz => 1280,
        _ => throw new ArgumentOutOfRangeException(nameof(band), band, null),
    };

    /// <summary>
    /// Typical receiver sensitivity of an ExpressLRS-class control link at a mid packet rate (about 250 Hz at 2.4 GHz,
    /// about 200 Hz at 900 MHz). A rule-of-thumb default for when the catalog gives none; null for bands not used for control.
    /// </summary>
    public static double? TypicalControlSensitivityDbm(FrequencyBand band) => band switch
    {
        FrequencyBand.Band900MHz => -112,
        FrequencyBand.Band2_4GHz => -105,
        _ => null,
    };

    /// <summary>Typical sensitivity of an FPV video receiver. A rule-of-thumb default; null for bands not used for video.</summary>
    public static double? TypicalVideoSensitivityDbm(FrequencyBand band) => band switch
    {
        FrequencyBand.Band5_8GHz => -90,
        FrequencyBand.Band1_3GHz => -95,
        _ => null,
    };
}
