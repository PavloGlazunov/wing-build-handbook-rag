using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

/// <param name="CruiseOverStall">Cruise speed as a multiple of stall speed.</param>
/// <param name="ThrustToWeight">Required static thrust as a fraction of all-up weight.</param>
/// <param name="WattsPerKg">Cruise electrical power per kilogram of all-up weight.</param>
public sealed record MissionCoefficients(double CruiseOverStall, double ThrustToWeight, double WattsPerKg);

/// <summary>
/// Project rules of thumb per mission type. Documented for users in data/guides/mission-presets.md;
/// keep both in sync.
/// </summary>
public static class MissionPresets
{
    public const MissionPreset Default = MissionPreset.LongRange;

    public static MissionCoefficients Get(MissionPreset preset) => preset switch
    {
        MissionPreset.LongRange => new(1.4, 0.35, 90),
        MissionPreset.Trainer => new(1.5, 0.5, 130),
        MissionPreset.Sport => new(2.0, 0.8, 200),
        MissionPreset.Glider => new(1.3, 0.3, 70),
        MissionPreset.Racer => new(3.0, 1.2, 350),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null),
    };
}
