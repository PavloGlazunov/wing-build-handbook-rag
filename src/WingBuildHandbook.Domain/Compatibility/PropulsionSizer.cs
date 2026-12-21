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
        Validate(request);

        List<string> assumptions = [];
        var auwKg = Units.GramsToKg(request.AuwG);

        var airDensity = Atmosphere.Density(request.TemperatureC, request.AltitudeM);
        if (Atmosphere.Describe(airDensity, request.TemperatureC, request.AltitudeM) is { } air) assumptions.Add(air);

        var wing = SizeWing(request, auwKg, airDensity, assumptions);

        // Targets: flight speed and static thrust from the mission preset.
        var preset = request.Preset ?? MissionPresets.Default;
        if (request.Preset is null) assumptions.Add($"No mission preset given; assuming {MissionPresets.Default}");
        var k = MissionPresets.Get(preset);

        var requiredThrustG = k.ThrustToWeight * request.AuwG;
        var thrustPerMotorG = requiredThrustG / request.MotorCount;
        assumptions.Add($"{preset} preset: static thrust {k.ThrustToWeight.ToInvariant("0.##")} × all-up weight" +
                        (request.MotorCount > 1 ? $", shared by {request.MotorCount} motors" : ""));

        var speeds = SizeSpeeds(request, wing.StallKmh, k, preset, assumptions);
        var packVoltage = PackVoltage(request, assumptions);
        var options = SuggestPropellers(request, thrustPerMotorG, speeds.PitchKmh, airDensity, packVoltage, assumptions);
        var (averageCurrentA, capacityMah) = BatteryCapacity(request, k, preset, auwKg, packVoltage, assumptions);
        var motorCheck = CheckMotor(request.Motor, request.MotorCount, packVoltage, airDensity, requiredThrustG, speeds.PitchKmh, assumptions);

        assumptions.Add("When the airframe maker recommends a motor and propeller, start from that recommendation");

        var hint = $"Confirm the choice in a propeller calculator or against the motor maker's thrust table: AUW {request.AuwG.ToInvariant("0")} g, " +
                   $"{thrustPerMotorG.ToInvariant("0")} g static thrust per motor" +
                   (speeds.PitchKmh is { } p ? $", pitch speed {p.ToInvariant("0")} km/h" : "") +
                   (request.Cells is { } c ? $", {c}S" : "");

        return new PropulsionSizing(request.AuwG, airDensity, request.WingAreaDm2, wing.RequiredAreaDm2, wing.AreaSufficient, wing.WingLoading, wing.AspectRatio, wing.StallKmh,
            preset, speeds.TargetKmh, speeds.PitchKmh, request.MotorCount, requiredThrustG, thrustPerMotorG, options, averageCurrentA, request.FlightTimeMin, capacityMah,
            motorCheck, assumptions, hint);
    }

    private sealed record WingSizing(double? RequiredAreaDm2, double? StallKmh, double? WingLoading, double? AspectRatio, bool? AreaSufficient);

    private sealed record SpeedTargets(double? TargetKmh, double? PitchKmh);

    private static void Validate(PropulsionRequest request)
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
    }

    /// <summary>Wing: stall speed from the area, or the area a wanted stall speed needs.</summary>
    private static WingSizing SizeWing(PropulsionRequest request, double auwKg, double airDensity, List<string> assumptions)
    {
        var cl = request.Cl ?? AeroModel.DefaultLiftCoefficient;
        if (request.Cl is null && (request.WingAreaDm2 is not null || request.TargetStallKmh is not null))
            assumptions.Add($"Lift coefficient unknown; using Cl = {AeroModel.DefaultLiftCoefficient.ToInvariant("0.0")}");

        double? requiredAreaDm2 = request.TargetStallKmh is { } wantedStall
            ? Units.M2ToDm2(AeroModel.WingAreaForStallM2(auwKg, Units.KmhToMs(wantedStall), cl, airDensity))
            : null;

        if (request.WingAreaDm2 is { } areaDm2)
        {
            double? aspectRatio = request.WingspanMm is { } spanMm ? AeroModel.AspectRatio(Units.MmToM(spanMm), Units.Dm2ToM2(areaDm2)) : null;
            bool? areaSufficient = requiredAreaDm2 is { } needed ? areaDm2 >= needed : null;
            return new WingSizing(requiredAreaDm2, Units.MsToKmh(AeroModel.StallSpeedMs(auwKg, Units.Dm2ToM2(areaDm2), cl, airDensity)),
                request.AuwG / areaDm2, aspectRatio, areaSufficient);
        }
        if (request.TargetStallKmh is { } target)
        {
            assumptions.Add($"Wing area not given: sized for the wanted stall speed of {target.ToInvariant("0.#")} km/h");
            return new WingSizing(requiredAreaDm2, target, request.AuwG / requiredAreaDm2!.Value, null, null);
        }

        assumptions.Add("Wing area and wanted stall speed both unknown: stall speed not estimated");
        return new WingSizing(requiredAreaDm2, null, null, null, null);
    }

    private static SpeedTargets SizeSpeeds(PropulsionRequest request, double? stallKmh, MissionCoefficients k, MissionPreset preset, List<string> assumptions)
    {
        double? targetKmh = request.TargetSpeedKmh;
        if (targetKmh is not null)
        {
            assumptions.Add($"Flight speed {targetKmh.Value.ToInvariant("0.#")} km/h taken from the request");
        }
        else if (stallKmh is { } stall)
        {
            targetKmh = stall * k.CruiseOverStall;
            assumptions.Add($"Flight speed = {k.CruiseOverStall.ToInvariant("0.#")} × stall speed ({preset} preset)");
        }

        if (targetKmh is not { } speed)
        {
            assumptions.Add("No flight speed and no stall speed: pitch speed unknown, so no propeller can be suggested");
            return new SpeedTargets(null, null);
        }

        assumptions.Add($"Pitch speed = {PitchSpeedOverFlightSpeed.ToInvariant("0.##")} × flight speed, and at least " +
                        $"{MinPitchSpeedOverStall.ToInvariant("0.#")} × stall speed");
        return new SpeedTargets(speed, Math.Max(PitchSpeedOverFlightSpeed * speed, MinPitchSpeedOverStall * (stallKmh ?? 0)));
    }

    private static double? PackVoltage(PropulsionRequest request, List<string> assumptions)
    {
        if (request.Cells is not { } cells)
        {
            assumptions.Add("Cell count unknown: motor KV, current, ESC rating and battery capacity cannot be estimated");
            return null;
        }

        if (request.CellV is null) assumptions.Add($"Nominal cell voltage unknown; using {BatteryDefaults.LiPoNominalCellV.ToInvariant("0.0")} V");
        return cells * (request.CellV ?? BatteryDefaults.LiPoNominalCellV);
    }

    private static List<PropOption> SuggestPropellers(
        PropulsionRequest request, double thrustPerMotorG, double? pitchSpeedKmh, double airDensity, double? packVoltage, List<string> assumptions)
    {
        if (pitchSpeedKmh is not { } pitchSpeed) return [];

        var options = PropOptions(thrustPerMotorG, Units.KmhToMs(pitchSpeed), request.MaxPropDiameterIn, airDensity, packVoltage);
        assumptions.Add($"Propeller model: thrust coefficient {ThrustCoefficient.ToInvariant("0.00")}, power coefficient " +
                        $"{PowerCoefficientAtReferencePitch.ToInvariant("0.000")} at pitch/diameter {ReferencePitchRatio.ToInvariant("0.00")} and proportional to it, " +
                        $"loaded RPM {(LoadedRpmFraction * 100).ToInvariant("0")} % of KV × voltage, motor and ESC efficiency {(DriveEfficiency * 100).ToInvariant("0")} %; " +
                        "real propellers differ, so the figures are approximate");
        if (options.Count == 0)
            assumptions.Add("No standard propeller" + (request.MaxPropDiameterIn is { } cap ? $" up to {cap.ToInvariant("0.#")} in" : "") +
                            $" gives this thrust and pitch speed with a pitch/diameter between {MinPitchRatio.ToInvariant("0.0")} and {MaxPitchRatio.ToInvariant("0.0")}; " +
                            "use more motors, a larger propeller or a lower speed");
        else if (packVoltage is not null)
            assumptions.Add($"ESC rating = {EscMargin.ToInvariant("0.##")} × full-throttle current, per motor");
        return options;
    }

    /// <summary>Battery capacity for the wanted flight time, at the preset's cruise power.</summary>
    private static (double? AverageCurrentA, double? CapacityMah) BatteryCapacity(
        PropulsionRequest request, MissionCoefficients k, MissionPreset preset, double auwKg, double? packVoltage, List<string> assumptions)
    {
        if (packVoltage is not { } volts) return (null, null);

        var averageCurrentA = k.WattsPerKg * auwKg / volts;
        assumptions.Add($"Average current from the {preset} preset's cruise power of {k.WattsPerKg.ToInvariant("0")} W/kg; full-throttle flying draws more");
        if (request.FlightTimeMin is not { } minutes) return (averageCurrentA, null);

        assumptions.Add($"{(BatteryDefaults.UsableFraction * 100).ToInvariant("0")} % of the battery capacity treated as usable");
        return (averageCurrentA, averageCurrentA * minutes / 60 / BatteryDefaults.UsableFraction * 1000);
    }

    /// <summary>
    /// For every standard diameter: the RPM that gives the thrust, then the pitch that gives the pitch speed at that
    /// RPM. Keeps the propellers with a usual pitch/diameter and returns those nearest to a cruise propeller's.
    /// </summary>
    private static List<PropOption> PropOptions(double thrustPerMotorG, double pitchSpeedMs, double? maxDiameterIn, double airDensity, double? packVoltage)
    {
        var thrustN = Units.GramsToKg(thrustPerMotorG) * AeroModel.Gravity;
        List<PropOption> options = [];
        foreach (var diameterIn in StandardDiametersIn.Where(d => maxDiameterIn is null || d <= maxDiameterIn))
        {
            var rpm = 60 * Math.Sqrt(thrustN / (ThrustCoefficient * airDensity * Math.Pow(diameterIn * MetersPerInch, 4)));
            var pitchIn = Math.Round(pitchSpeedMs / (rpm / 60) / MetersPerInch * 2, MidpointRounding.AwayFromZero) / 2;
            if (pitchIn <= 0 || pitchIn / diameterIn is < MinPitchRatio or > MaxPitchRatio) continue;

            var shaftW = ShaftPowerW(rpm, diameterIn, pitchIn, airDensity);
            var electricalW = shaftW / DriveEfficiency;
            double? currentA = packVoltage is { } v ? electricalW / v : null;
            options.Add(new PropOption(diameterIn, pitchIn, rpm, Units.MsToKmh(rpm / 60 * pitchIn * MetersPerInch), thrustPerMotorG, shaftW, electricalW,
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
        var thrustG = Units.KgToGrams(StaticThrustN(rpm, diameterIn, airDensity) / AeroModel.Gravity);
        var electricalW = ShaftPowerW(rpm, diameterIn, pitchIn, airDensity) / DriveEfficiency;
        var currentA = electricalW / volts;
        var pitchSpeedKmh = Units.MsToKmh(rpm / 60 * pitchIn * MetersPerInch);

        assumptions.Add($"{motor.Name} checked at full throttle with a {diameterIn.ToInvariant("0.#")}x{pitchIn.ToInvariant("0.#")} propeller on {volts.ToInvariant("0.0")} V" +
                        (motor.MaxThrustG is { } sheet ? $"; its datasheet thrust is {sheet.ToInvariant("0")} g, which may be for another propeller or voltage" : ""));

        return new MotorPropCheck(motor.Name, rpm, pitchSpeedKmh, thrustG, electricalW, currentA, motor.MaxThrustG,
            MotorVerdict.FromRatio(thrustG * motorCount / requiredThrustG),
            requiredPitchSpeedKmh is { } needed ? MotorVerdict.FromRatio(pitchSpeedKmh / needed) : MotorCheck.Unknown,
            motor.MaxCurrentA is { } limit ? currentA <= limit : null);
    }

    private static void RequirePositive(double value, string name)
    {
        if (!(value > 0)) throw new ArgumentOutOfRangeException(name, value, "must be positive");
    }

    private static void RequirePositiveOrNull(double? value, string name)
    {
        if (value is { } v) RequirePositive(v, name);
    }
}
