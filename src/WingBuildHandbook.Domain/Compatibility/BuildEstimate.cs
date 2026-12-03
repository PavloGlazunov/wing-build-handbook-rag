namespace WingBuildHandbook.Domain.Compatibility;

public enum MotorCheck { Ok, Marginal, Insufficient, Unknown }

/// <summary>How cruise power was obtained: the preset W/kg rule of thumb or the drag polar of the airframe.</summary>
public enum PowerModel { Preset, Polar }

/// <summary>What ends a mission first: the battery (out-and-back radius), the control link or the video link.</summary>
public enum RangeLimit { Battery, ControlLink, VideoLink }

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
    string? VerificationHint,
    PowerModel PowerModel = PowerModel.Preset,
    double? LiftToDrag = null,
    double? AvionicsW = null,
    double WindKmh = 0,
    double? RadiusKm = null,
    double? ControlRangeKm = null,
    double? VideoRangeKm = null,
    RangeLimit? LimitingFactor = null,
    double AirDensityKgM3 = AeroModel.AirDensity);
