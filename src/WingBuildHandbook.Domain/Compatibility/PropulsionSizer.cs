using System.Globalization;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>
/// First-order sizing of an electric fixed-wing power train from the airplane's weight and wing: air density →
/// stall speed (or the wing area a wanted stall speed needs) → target speed and static thrust from the mission
/// preset → propellers that give that thrust and pitch speed → motor KV, full-throttle current, ESC rating and
/// the battery capacity for a flight time. Propeller thrust and power use fixed coefficients, so the result is a
/// starting point for a propeller calculator or a thrust-stand table, not a replacement. Documented for users in
/// data/guides/propulsion-sizing.md; keep both in sync.
/// </summary>
public static class PropulsionSizer
{
    /// <summary>Static thrust coefficient of a typical two-blade propeller: T = CT · ρ · n² · D⁴.</summary>
    public const double ThrustCoefficient = 0.10;
    /// <summary>Power coefficient of a propeller with pitch/diameter 0.47 (a 10x4.7); it scales with pitch/diameter: P = CP · ρ · n³ · D⁵.</summary>
    public const double PowerCoefficientAtReferencePitch = 0.045;
    public const double ReferencePitchRatio = 0.47;
    /// <summary>Loaded full-throttle RPM as a fraction of the no-load KV · V.</summary>
    public const double LoadedRpmFraction = 0.82;
    /// <summary>Motor and ESC efficiency at full throttle.</summary>
    public const double DriveEfficiency = 0.82;
    /// <summary>Pitch speed over the wanted flight speed: a propeller stops pulling as the airplane nears its pitch speed.</summary>
    public const double PitchSpeedOverFlightSpeed = 1.25;
    /// <summary>Lowest pitch speed worth fitting, as a multiple of stall speed.</summary>
    public const double MinPitchSpeedOverStall = 2.5;
    public const double EscMargin = 1.25;
    public const double UsableCapacityFraction = 0.8;
    public const double DefaultCl = 1.0;
    public const double DefaultCellV = 3.7;
    public const int MaxOptions = 4;

    private const double MinPitchRatio = 0.4, MaxPitchRatio = 1.0, PreferredPitchRatio = 0.65;
    private const double MetersPerInch = 0.0254;

    private static readonly double[] StandardDiametersIn = [5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 20, 22];

    /// <summary>RPM at which a propeller of the given pitch advances at the pitch speed.</summary>
    public static double RpmForPitchSpeed(double pitchSpeedMs, double pitchIn) => pitchSpeedMs * 60 / (pitchIn * MetersPerInch);

    /// <summary>Motor KV that reaches the RPM under load on the given pack voltage.</summary>
    public static double KvForRpm(double rpm, double packVoltage) => rpm / (packVoltage * LoadedRpmFraction);

    public static double StaticThrustN(double rpm, double diameterIn, double airDensity)
    {
        var n = rpm / 60;
        return ThrustCoefficient * airDensity * n * n * Math.Pow(diameterIn * MetersPerInch, 4);
    }

    public static double ShaftPowerW(double rpm, double diameterIn, double pitchIn, double airDensity)
    {
        var n = rpm / 60;
        var cp = PowerCoefficientAtReferencePitch * (pitchIn / diameterIn) / ReferencePitchRatio;
        return cp * airDensity * n * n * n * Math.Pow(diameterIn * MetersPerInch, 5);
    }

    public static PropulsionSizing Size(PropulsionRequest request)
    {
        RequirePositive(request.AuwG, nameof(request.AuwG));
        if (request.MotorCount < 1) throw new ArgumentOutOfRangeException(nameof(request.MotorCount), request.MotorCount, "must be at least 1");
        RequirePositiveOrNull(request.WingAreaDm2, nameof(request.WingAreaDm2));
        RequirePositiveOrNull(request.WingspanMm, nameof(request.WingspanMm));
        RequirePositiveOrNull(request.Cl, nameof(request.Cl));
        RequirePositiveOrNull(request.TargetStallKmh, nameof(request.TargetStallKmh));
        RequirePositiveOrNull(request.Cells, nameof(request.Cells));
        RequirePositiveOrNull(request.CellV, nameof(request.CellV));
        RequirePositiveOrNull(request.TargetSpeedKmh, nameof(request.TargetSpeedKmh));
        RequirePositiveOrNull(request.MaxPropDiameterIn, nameof(request.MaxPropDiameterIn));
        RequirePositiveOrNull(request.FlightTimeMin, nameof(request.FlightTimeMin));

        var ci = CultureInfo.InvariantCulture;
        var assumptions = new List<string>();
        var auwKg = request.AuwG / 1000.0;

        var airDensity = Atmosphere.Density(request.TemperatureC, request.AltitudeM);
        if (Atmosphere.Describe(airDensity, request.TemperatureC, request.AltitudeM) is { } air) assumptions.Add(air);

        // Wing: stall speed from the area, or the area a wanted stall speed needs.
        var cl = request.Cl ?? DefaultCl;
        if (request.Cl is null && (request.WingAreaDm2 is not null || request.TargetStallKmh is not null))
            assumptions.Add($"Lift coefficient unknown; using Cl = {DefaultCl.ToString("0.0", ci)}");

        double? requiredAreaDm2 = request.TargetStallKmh is { } wantedStall
            ? AeroModel.WingAreaForStallM2(auwKg, wantedStall / 3.6, cl, airDensity) * 100
            : null;
        double? stallKmh = null, wingLoading = null, aspectRatio = null;
        bool? areaSufficient = null;
        if (request.WingAreaDm2 is { } areaDm2)
        {
            stallKmh = AeroModel.StallSpeedMs(auwKg, areaDm2 / 100.0, cl, airDensity) * 3.6;
            wingLoading = request.AuwG / areaDm2;
            if (request.WingspanMm is { } spanMm) aspectRatio = AeroModel.AspectRatio(spanMm / 1000.0, areaDm2 / 100.0);
            if (requiredAreaDm2 is { } needed) areaSufficient = areaDm2 >= needed;
        }
        else if (request.TargetStallKmh is { } target)
        {
            stallKmh = target;
            wingLoading = request.AuwG / requiredAreaDm2!.Value;
            assumptions.Add($"Wing area not given: sized for the wanted stall speed of {target.ToString("0.#", ci)} km/h");
        }
        else
        {
            assumptions.Add("Wing area and wanted stall speed both unknown: stall speed not estimated");
        }

        // Targets: flight speed and static thrust from the mission preset.
        var preset = request.Preset ?? MissionPresets.Default;
        if (request.Preset is null) assumptions.Add($"No mission preset given; assuming {MissionPresets.Default}");
        var k = MissionPresets.Get(preset);

        var requiredThrustG = k.ThrustToWeight * request.AuwG;
        var thrustPerMotorG = requiredThrustG / request.MotorCount;
        assumptions.Add($"{preset} preset: static thrust {k.ThrustToWeight.ToString("0.##", ci)} × all-up weight" +
                        (request.MotorCount > 1 ? $", shared by {request.MotorCount} motors" : ""));

        double? targetSpeedKmh = request.TargetSpeedKmh;
        if (targetSpeedKmh is not null) assumptions.Add($"Flight speed {targetSpeedKmh.Value.ToString("0.#", ci)} km/h taken from the request");
        else if (stallKmh is { } s)
        {
            targetSpeedKmh = s * k.CruiseOverStall;
            assumptions.Add($"Flight speed = {k.CruiseOverStall.ToString("0.#", ci)} × stall speed ({preset} preset)");
        }

        double? pitchSpeedKmh = null;
        if (targetSpeedKmh is { } speed)
        {
            pitchSpeedKmh = Math.Max(PitchSpeedOverFlightSpeed * speed, MinPitchSpeedOverStall * (stallKmh ?? 0));
            assumptions.Add($"Pitch speed = {PitchSpeedOverFlightSpeed.ToString("0.##", ci)} × flight speed, and at least " +
                            $"{MinPitchSpeedOverStall.ToString("0.#", ci)} × stall speed");
        }
        else
        {
            assumptions.Add("No flight speed and no stall speed: pitch speed unknown, so no propeller can be suggested");
        }

        // Pack voltage.
        double? packVoltage = null;
        if (request.Cells is { } cells)
        {
            packVoltage = cells * (request.CellV ?? DefaultCellV);
            if (request.CellV is null) assumptions.Add($"Nominal cell voltage unknown; using {DefaultCellV.ToString("0.0", ci)} V");
        }
        else
        {
            assumptions.Add("Cell count unknown: motor KV, current, ESC rating and battery capacity cannot be estimated");
        }

        var options = pitchSpeedKmh is { } pitchSpeed
            ? PropOptions(thrustPerMotorG, pitchSpeed / 3.6, request.MaxPropDiameterIn, airDensity, packVoltage)
            : [];
        if (pitchSpeedKmh is not null)
        {
            assumptions.Add($"Propeller model: thrust coefficient {ThrustCoefficient.ToString("0.00", ci)}, power coefficient " +
                            $"{PowerCoefficientAtReferencePitch.ToString("0.000", ci)} at pitch/diameter {ReferencePitchRatio.ToString("0.00", ci)} and proportional to it, " +
                            $"loaded RPM {(LoadedRpmFraction * 100).ToString("0", ci)} % of KV × voltage, motor and ESC efficiency {(DriveEfficiency * 100).ToString("0", ci)} %; " +
                            "real propellers differ, so the figures are approximate");
            if (options.Count == 0)
                assumptions.Add("No standard propeller" + (request.MaxPropDiameterIn is { } cap ? $" up to {cap.ToString("0.#", ci)} in" : "") +
                                $" gives this thrust and pitch speed with a pitch/diameter between {MinPitchRatio.ToString("0.0", ci)} and {MaxPitchRatio.ToString("0.0", ci)}; " +
                                "use more motors, a larger propeller or a lower speed");
            else if (packVoltage is not null)
                assumptions.Add($"ESC rating = {EscMargin.ToString("0.##", ci)} × full-throttle current, per motor");
        }

        // Battery capacity for the wanted flight time, at the preset's cruise power.
        double? averageCurrentA = null, capacityMah = null;
        if (packVoltage is { } volts)
        {
            averageCurrentA = k.WattsPerKg * auwKg / volts;
            assumptions.Add($"Average current from the {preset} preset's cruise power of {k.WattsPerKg.ToString("0", ci)} W/kg; full-throttle flying draws more");
            if (request.FlightTimeMin is { } minutes)
            {
                capacityMah = averageCurrentA.Value * minutes / 60 / UsableCapacityFraction * 1000;
                assumptions.Add($"{(UsableCapacityFraction * 100).ToString("0", ci)} % of the battery capacity treated as usable");
            }
        }

        var motorCheck = CheckMotor(request.Motor, request.MotorCount, packVoltage, airDensity, requiredThrustG, pitchSpeedKmh, assumptions);

        assumptions.Add("When the airframe maker recommends a motor and propeller, start from that recommendation");

        var hint = $"Confirm the choice in a propeller calculator or against the motor maker's thrust table: AUW {request.AuwG.ToString("0", ci)} g, " +
                   $"{thrustPerMotorG.ToString("0", ci)} g static thrust per motor" +
                   (pitchSpeedKmh is { } p ? $", pitch speed {p.ToString("0", ci)} km/h" : "") +
                   (request.Cells is { } c ? $", {c}S" : "");

        return new PropulsionSizing(request.AuwG, airDensity, request.WingAreaDm2, requiredAreaDm2, areaSufficient, wingLoading, aspectRatio, stallKmh,
            preset, targetSpeedKmh, pitchSpeedKmh, request.MotorCount, requiredThrustG, thrustPerMotorG, options, averageCurrentA, request.FlightTimeMin, capacityMah,
            motorCheck, assumptions, hint);
    }

    /// <summary>
    /// For every standard diameter: the RPM that gives the thrust, then the pitch that gives the pitch speed at that
    /// RPM. Keeps the propellers with a usual pitch/diameter and returns those nearest to a cruise propeller's.
    /// </summary>
    private static List<PropOption> PropOptions(double thrustPerMotorG, double pitchSpeedMs, double? maxDiameterIn, double airDensity, double? packVoltage)
    {
        var thrustN = thrustPerMotorG / 1000.0 * AeroModel.Gravity;
        var options = new List<PropOption>();
        foreach (var diameterIn in StandardDiametersIn.Where(d => maxDiameterIn is null || d <= maxDiameterIn))
        {
            var rpm = 60 * Math.Sqrt(thrustN / (ThrustCoefficient * airDensity * Math.Pow(diameterIn * MetersPerInch, 4)));
            var pitchIn = Math.Round(pitchSpeedMs / (rpm / 60) / MetersPerInch * 2, MidpointRounding.AwayFromZero) / 2;
            if (pitchIn <= 0 || pitchIn / diameterIn is < MinPitchRatio or > MaxPitchRatio) continue;

            var shaftW = ShaftPowerW(rpm, diameterIn, pitchIn, airDensity);
            var electricalW = shaftW / DriveEfficiency;
            double? currentA = packVoltage is { } v ? electricalW / v : null;
            options.Add(new PropOption(diameterIn, pitchIn, rpm, rpm / 60 * pitchIn * MetersPerInch * 3.6, thrustPerMotorG, shaftW, electricalW,
                packVoltage is { } volts ? KvForRpm(rpm, volts) : null, currentA, currentA * EscMargin));
        }
        return options.OrderBy(o => Math.Abs(o.PitchIn / o.DiameterIn - PreferredPitchRatio)).Take(MaxOptions).OrderBy(o => o.DiameterIn).ToList();
    }

    private static MotorPropCheck? CheckMotor(ExistingMotor? motor, int motorCount, double? packVoltage, double airDensity,
        double requiredThrustG, double? requiredPitchSpeedKmh, List<string> assumptions)
    {
        if (motor is null) return null;
        if (motor.Kv is not { } kv || motor.PropDiameterIn is not { } diameterIn || motor.PropPitchIn is not { } pitchIn || packVoltage is not { } volts)
        {
            assumptions.Add($"{motor.Name}: KV, propeller size or cell count unknown; the motor is not checked");
            return null;
        }

        var rpm = LoadedRpmFraction * kv * volts;
        var thrustG = StaticThrustN(rpm, diameterIn, airDensity) / AeroModel.Gravity * 1000;
        var electricalW = ShaftPowerW(rpm, diameterIn, pitchIn, airDensity) / DriveEfficiency;
        var currentA = electricalW / volts;
        var pitchSpeedKmh = rpm / 60 * pitchIn * MetersPerInch * 3.6;

        var ci = CultureInfo.InvariantCulture;
        assumptions.Add($"{motor.Name} checked at full throttle with a {diameterIn.ToString("0.#", ci)}x{pitchIn.ToString("0.#", ci)} propeller on {volts.ToString("0.0", ci)} V" +
                        (motor.MaxThrustG is { } sheet ? $"; its datasheet thrust is {sheet.ToString("0", ci)} g, which may be for another propeller or voltage" : ""));

        return new MotorPropCheck(motor.Name, rpm, pitchSpeedKmh, thrustG, electricalW, currentA, motor.MaxThrustG,
            Verdict(thrustG * motorCount / requiredThrustG),
            requiredPitchSpeedKmh is { } needed ? Verdict(pitchSpeedKmh / needed) : MotorCheck.Unknown,
            motor.MaxCurrentA is { } limit ? currentA <= limit : null);
    }

    private static MotorCheck Verdict(double ratio) => ratio >= 1.0 ? MotorCheck.Ok : ratio >= 0.8 ? MotorCheck.Marginal : MotorCheck.Insufficient;

    private static void RequirePositive(double value, string name)
    {
        if (!(value > 0)) throw new ArgumentOutOfRangeException(name, value, "must be positive");
    }

    private static void RequirePositiveOrNull(double? value, string name)
    {
        if (value is { } v) RequirePositive(v, name);
    }
}
