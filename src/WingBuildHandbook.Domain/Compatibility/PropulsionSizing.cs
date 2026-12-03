using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>A motor that is already chosen, with the propeller it is run with; checked instead of only recommended.</summary>
public sealed record ExistingMotor(string Name, int? Kv, double? PropDiameterIn, double? PropPitchIn, double? MaxCurrentA, double? MaxThrustG);

/// <summary>
/// What is known about the airplane and the wanted flying. Only <see cref="AuwG"/> is required; every figure that
/// needs a missing input comes back null with an assumption that names the input.
/// </summary>
public sealed record PropulsionRequest(
    double AuwG,
    double? WingAreaDm2 = null,
    double? WingspanMm = null,
    double? Cl = null,
    double? TargetStallKmh = null,
    int? Cells = null,
    double? CellV = null,
    int MotorCount = 1,
    MissionPreset? Preset = null,
    double? TargetSpeedKmh = null,
    double? MaxPropDiameterIn = null,
    double? FlightTimeMin = null,
    double? TemperatureC = null,
    double? AltitudeM = null,
    ExistingMotor? Motor = null);

/// <summary>One propeller that delivers the required static thrust per motor, with the motor and ESC it asks for.</summary>
public sealed record PropOption(
    double DiameterIn,
    double PitchIn,
    double Rpm,
    double PitchSpeedKmh,
    double StaticThrustG,
    double ShaftPowerW,
    double ElectricalPowerW,
    double? MotorKv,
    double? MaxCurrentA,
    double? EscRatingA);

/// <summary>Full-throttle figures of an existing motor and propeller on the given pack, per motor, with verdicts.</summary>
public sealed record MotorPropCheck(
    string Motor,
    double LoadedRpm,
    double PitchSpeedKmh,
    double StaticThrustG,
    double ElectricalPowerW,
    double MaxCurrentA,
    double? DatasheetThrustG,
    MotorCheck Thrust,
    MotorCheck PitchSpeed,
    bool? CurrentWithinMotorLimit);

/// <summary>
/// Output of <see cref="PropulsionSizer"/>. Null means the inputs needed for that figure were missing;
/// <see cref="Assumptions"/> says which and what defaults and coefficients were applied.
/// </summary>
public sealed record PropulsionSizing(
    double AuwG,
    double AirDensityKgM3,
    double? WingAreaDm2,
    double? RequiredWingAreaDm2,
    bool? WingAreaSufficient,
    double? WingLoadingGdm2,
    double? AspectRatio,
    double? StallSpeedKmh,
    MissionPreset MissionPreset,
    double? TargetSpeedKmh,
    double? PitchSpeedKmh,
    int MotorCount,
    double RequiredThrustG,
    double RequiredThrustPerMotorG,
    IReadOnlyList<PropOption> PropOptions,
    double? AverageCurrentA,
    double? FlightTimeMin,
    double? BatteryCapacityMah,
    MotorPropCheck? ExistingMotor,
    IReadOnlyList<string> Assumptions,
    string VerificationHint);
