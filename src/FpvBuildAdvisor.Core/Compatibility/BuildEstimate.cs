namespace FpvBuildAdvisor.Core.Compatibility;

public enum MotorCheck { Ok, Marginal, Insufficient, Unknown }

/// <summary>
/// Output of <see cref="BuildEstimator"/>. Null means the inputs needed for that figure were missing;
/// <see cref="Assumptions"/> says which and what defaults were applied.
/// </summary>
public sealed record BuildEstimate(
    double TotalWeightG,
    double? PayloadMarginG,
    double? WingLoadingGdm2,
    double? StallSpeedKmh,
    double? CruiseSpeedKmh,
    double? RequiredThrustG,
    double? RequiredPowerW,
    double? CruiseCurrentA,
    double? EnergyWh,
    double? FlightTimeMin,
    double? RangeKm,
    MotorCheck MotorCheck,
    IReadOnlyList<string> Assumptions,
    string? VerificationHint);
