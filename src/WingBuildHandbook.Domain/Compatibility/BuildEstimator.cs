using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>
/// First-order fixed-wing performance estimate from catalog data: wing loading → stall speed, mission preset →
/// cruise speed and static thrust, drag polar (or the preset W/kg when the geometry is unknown) → cruise power,
/// battery energy → endurance, wind and reserve → out-and-back radius, link budgets → control and video range.
/// </summary>
public static class BuildEstimator
{
    /// <summary>Zero-lift drag of a small foam airplane including fuselage, antennas and gaps; the catalog's Cd0 overrides it.</summary>
    private const double DefaultCd0 = 0.06;
    /// <summary>Oswald efficiency of a low-aspect-ratio foam wing.</summary>
    private const double OswaldEfficiency = 0.65;
    /// <summary>Motor × ESC × propeller efficiency in cruise.</summary>
    private const double PropulsionEfficiency = 0.5;
    private const double DefaultControlTxPowerMw = 250;

    private static readonly ComponentType[] AvionicsTypes =
        [ComponentType.FlightController, ComponentType.Receiver, ComponentType.Gps, ComponentType.Vtx, ComponentType.Camera];

    public static BuildEstimate Estimate(IReadOnlyList<PartQty> parts, double payloadG = 0, MissionPreset? preset = null, double? cruiseSpeedKmh = null,
        double windKmh = 0, double? controlTxPowerMw = null, PowerModel? powerModel = null, double? temperatureC = null, double? altitudeM = null)
    {
        if (windKmh < 0) throw new ArgumentOutOfRangeException(nameof(windKmh), windKmh, "must not be negative");
        if (controlTxPowerMw is <= 0) throw new ArgumentOutOfRangeException(nameof(controlTxPowerMw), controlTxPowerMw, "must be positive");

        List<string> assumptions = [];
        var airDensity = Atmosphere.Density(temperatureC, altitudeM);
        if (Atmosphere.Describe(airDensity, temperatureC, altitudeM) is { } air) assumptions.Add(air);

        var auwG = AllUpWeightG(parts, payloadG, assumptions);
        var airframe = parts.FirstOfType(ComponentType.Airframe);
        var battery = parts.FirstOfType(ComponentType.Battery);
        var missionPreset = ResolvePreset(preset ?? airframe?.MissionPreset, assumptions);
        var setup = new Setup(parts, airframe, battery, parts.FirstOrDefault(p => p.Component.Type == ComponentType.Motor),
            Cells: battery?.CellsMin ?? battery?.CellsMax,
            CellV: battery is null ? null : battery.NominalCellV ?? BatteryDefaults.AssumedCellV(battery.Chemistry),
            auwG, airDensity, missionPreset, MissionPresets.Get(missionPreset), assumptions);

        var flight = Perform(setup, cruiseSpeedKmh, powerModel);
        var endurance = Energy(setup, flight.Power, flight.Cruise, windKmh);

        var controlRangeKm = ControlRangeKm(parts, controlTxPowerMw, assumptions);
        var videoRangeKm = VideoRangeKm(parts, assumptions);
        if (controlRangeKm is not null || videoRangeKm is not null)
            assumptions.Add($"Link ranges are free-space line of sight with a {LinkBudget.DefaultFadeMarginDb.ToInvariant("0")} dB fade margin and " +
                            $"{LinkBudget.DefaultAntennaGainDbi.ToInvariant("0")} dBi antennas unless the catalog says otherwise; real range is shorter");

        return new BuildEstimate(auwG, flight.PayloadMargin, flight.WingLoading, flight.Stall, flight.Cruise, flight.Thrust, flight.Power, endurance.CruiseCurrent,
            endurance.EnergyWh, endurance.FlightTimeMin, endurance.RangeKm, flight.MotorCheck, assumptions, Hint(setup),
            flight.Model, flight.LiftToDrag, flight.AvionicsW, windKmh, endurance.RadiusKm, controlRangeKm, videoRangeKm,
            LimitingLink(endurance.RadiusKm, controlRangeKm, videoRangeKm), airDensity);
    }

    /// <summary>Everything the stages share, resolved once: the parts that matter, the all-up weight, the air and the mission preset.</summary>
    private sealed record Setup(
        IReadOnlyList<PartQty> Parts, Component? Airframe, Component? Battery, PartQty? Motor, int? Cells, double? CellV,
        double AuwG, double AirDensity, MissionPreset Preset, MissionCoefficients K, List<string> Assumptions)
    {
        public double AuwKg => Units.GramsToKg(AuwG);
    }

    private sealed record Flight(
        double? PayloadMargin, double? WingLoading, double? Stall, double? Cruise, double? Thrust, double? Power,
        double? LiftToDrag, double? AvionicsW, MotorCheck MotorCheck, PowerModel Model)
    {
        public static readonly Flight None = new(null, null, null, null, null, null, null, null, MotorCheck.Unknown, PowerModel.Preset);
    }

    private sealed record CruisePower(double Power, PowerModel Model, double? LiftToDrag, double? AvionicsW);

    private sealed record Endurance(double? EnergyWh, double? CruiseCurrent, double? FlightTimeMin, double? RangeKm, double? RadiusKm)
    {
        public static readonly Endurance None = new(null, null, null, null, null);
    }

    private static double AllUpWeightG(IReadOnlyList<PartQty> parts, double payloadG, List<string> assumptions)
    {
        var unknownWeight = parts.Where(p => p.Component.WeightGrams is null).Select(p => p.Component.Name).ToList();
        if (unknownWeight.Count > 0) assumptions.Add($"Weight unknown for {string.Join(", ", unknownWeight)}; excluded from all-up weight");
        if (payloadG > 0) assumptions.Add($"Payload {payloadG.ToInvariant("0")} g included in all-up weight");
        return parts.Sum(p => (p.Component.WeightGrams ?? 0) * p.Qty) + payloadG;
    }

    private static MissionPreset ResolvePreset(MissionPreset? given, List<string> assumptions)
    {
        if (given is { } preset) return preset;
        assumptions.Add($"No mission preset given; assuming {MissionPresets.Default}");
        return MissionPresets.Default;
    }

    /// <summary>Margin to the maximum take-off weight, speeds, thrust, cruise power and the motor check: what needs the airframe and a weight.</summary>
    private static Flight Perform(Setup x, double? cruiseSpeedKmh, PowerModel? powerModel)
    {
        if (x.Airframe is not { } airframe)
        {
            x.Assumptions.Add("No airframe in parts: stall/cruise speed, thrust, power and range cannot be estimated");
            return Flight.None;
        }
        if (x.AuwG <= 0)
        {
            x.Assumptions.Add("All-up weight is zero (no part weights known): speeds, thrust, power and range cannot be estimated");
            return Flight.None with { PayloadMargin = airframe.MaxTakeoffWeightG };
        }

        double? payloadMargin = null;
        if (airframe.MaxTakeoffWeightG is { } mtow) payloadMargin = mtow - x.AuwG;
        else x.Assumptions.Add($"{airframe.Name}: maximum take-off weight unknown");

        var (wingLoading, stall) = WingLoadingAndStall(x, airframe);
        var cruise = CruiseSpeed(x, cruiseSpeedKmh, stall);
        var thrust = x.K.ThrustToWeight * x.AuwG;
        var power = CruisePowerW(x, airframe, cruise, powerModel);
        var motorCheck = CheckMotor(x, thrust);
        return new Flight(payloadMargin, wingLoading, stall, cruise, thrust, power.Power, power.LiftToDrag, power.AvionicsW, motorCheck, power.Model);
    }

    private static (double? WingLoading, double? Stall) WingLoadingAndStall(Setup x, Component airframe)
    {
        if (airframe.WingAreaDm2 is not { } areaDm2 || areaDm2 <= 0)
        {
            x.Assumptions.Add($"{airframe.Name}: wing area unknown; stall speed not estimated");
            return (null, null);
        }

        var cl = airframe.LiftCoefficientCl ?? AeroModel.DefaultLiftCoefficient;
        if (airframe.LiftCoefficientCl is null) x.Assumptions.Add($"Lift coefficient unknown; using Cl = {AeroModel.DefaultLiftCoefficient.ToInvariant("0.##")}");
        return (x.AuwG / areaDm2, Units.MsToKmh(AeroModel.StallSpeedMs(x.AuwKg, Units.Dm2ToM2(areaDm2), cl, x.AirDensity)));
    }

    private static double? CruiseSpeed(Setup x, double? explicitKmh, double? stall)
    {
        if (explicitKmh is { } given)
        {
            x.Assumptions.Add($"Cruise speed {given.ToInvariant("0.#")} km/h taken from the request");
            return given;
        }
        if (stall is not { } s) return null;

        x.Assumptions.Add($"Cruise speed = {x.K.CruiseOverStall.ToInvariant("0.#")} × stall speed ({x.Preset} preset)");
        return s * x.K.CruiseOverStall;
    }

    /// <summary>The drag polar when the wing and the cruise speed are known, the preset's W/kg otherwise (or when the caller asks for it).</summary>
    private static CruisePower CruisePowerW(Setup x, Component airframe, double? cruise, PowerModel? powerModel)
    {
        var presetPowerW = x.K.WattsPerKg * x.AuwKg;
        var polarPossible = airframe is { WingspanMm: > 0, WingAreaDm2: > 0 } && cruise is > 0;
        if (powerModel == PowerModel.Preset || !polarPossible)
        {
            if (powerModel != PowerModel.Preset)
                x.Assumptions.Add("Wingspan, wing area or cruise speed unknown: cruise power taken from the mission preset instead of the drag polar");
            x.Assumptions.Add($"{x.Preset} preset: thrust/weight {x.K.ThrustToWeight.ToInvariant("0.##")}, cruise power {x.K.WattsPerKg.ToInvariant("0")} W/kg");
            return new CruisePower(presetPowerW, PowerModel.Preset, null, null);
        }

        var cd0 = airframe.Cd0 ?? DefaultCd0;
        var spanM = Units.MmToM(airframe.WingspanMm!.Value);
        var areaM2 = Units.Dm2ToM2(airframe.WingAreaDm2!.Value);
        var point = AeroModel.Cruise(x.AuwKg, Units.KmhToMs(cruise!.Value), spanM, areaM2, cd0, OswaldEfficiency, x.AirDensity);
        var avionicsW = AvionicsPowerW(x.Parts, x.Cells, x.CellV, x.Assumptions);
        var power = point.AeroPowerW / PropulsionEfficiency + avionicsW;

        var cd0Source = airframe.Cd0 is null ? "default, none in the catalog" : "from the catalog";
        x.Assumptions.Add($"Cruise power from the drag polar: CD0 {cd0.ToInvariant("0.0##")} ({cd0Source}), Oswald e {OswaldEfficiency.ToInvariant("0.00")}, " +
                          $"aspect ratio {AeroModel.AspectRatio(spanM, areaM2).ToInvariant("0.0")}, L/D {point.LiftToDrag.ToInvariant("0.0")}, " +
                          $"propulsion efficiency {(PropulsionEfficiency * 100).ToInvariant("0")} %, plus {avionicsW.ToInvariant("0.0")} W of avionics");
        x.Assumptions.Add($"{x.Preset} preset: thrust/weight {x.K.ThrustToWeight.ToInvariant("0.##")}");
        if (power < 0.5 * presetPowerW)
            x.Assumptions.Add($"The polar gives {power.ToInvariant("0")} W, under half of the {x.Preset} preset's {presetPowerW.ToInvariant("0")} W; " +
                              "fuselage, antennas and rough finish usually cost more, so treat endurance and range as optimistic");
        return new CruisePower(power, PowerModel.Polar, point.LiftToDrag, avionicsW);
    }

    private static MotorCheck CheckMotor(Setup x, double thrust)
    {
        if (x.Motor is not { } motor)
        {
            x.Assumptions.Add("No motor in parts; thrust not checked");
            return MotorCheck.Unknown;
        }
        if (motor.Component.MaxThrustG is not { } maxThrust)
        {
            x.Assumptions.Add($"{motor.Component.Name}: maximum thrust unknown");
            return MotorCheck.Unknown;
        }
        return MotorVerdict.FromRatio(maxThrust * motor.Qty / thrust);
    }

    /// <summary>Pack energy, then current, endurance, still-air range and out-and-back radius at the cruise power.</summary>
    private static Endurance Energy(Setup x, double? power, double? cruise, double windKmh)
    {
        if (x.Battery is not { } battery)
        {
            x.Assumptions.Add("No battery in parts: energy, endurance and range cannot be estimated");
            return Endurance.None;
        }
        if (battery.CapacityMah is not { } mah || x.Cells is not { } cells || x.CellV is not { } cellV)
        {
            x.Assumptions.Add($"{battery.Name}: capacity or cell count unknown; energy not estimated");
            return Endurance.None;
        }

        if (battery.NominalCellV is null) x.Assumptions.Add($"Nominal cell voltage unknown; using {cellV.ToInvariant("0.0")} V");
        var energyWh = mah / 1000.0 * cells * cellV;
        x.Assumptions.Add($"{(BatteryDefaults.UsableFraction * 100).ToInvariant("0")} % of pack energy treated as usable");
        if (power is not { } p || p <= 0) return new Endurance(energyWh, null, null, null, null);

        var hours = energyWh * BatteryDefaults.UsableFraction / p;
        var cruiseCurrent = p / (cells * cellV);
        if (cruise is not { } speed) return new Endurance(energyWh, cruiseCurrent, hours * 60, null, null);

        x.Assumptions.Add("Range is still-air one-way flight on the usable energy; see the radius for a trip that returns");
        var radiusKm = RoundTrip.RadiusKm(hours, speed, windKmh, RoundTrip.DefaultReserveFraction);
        x.Assumptions.Add(radiusKm is null
            ? $"A {windKmh.ToInvariant("0.#")} km/h wind is not below the airspeed {speed.ToInvariant("0.#")} km/h: no return trip is possible"
            : $"Radius assumes a {windKmh.ToInvariant("0.#")} km/h wind (headwind on the way out, tailwind back) and keeps " +
              $"{(RoundTrip.DefaultReserveFraction * 100).ToInvariant("0")} % of the endurance in reserve; take-off and climb energy are not included");
        return new Endurance(energyWh, cruiseCurrent, hours * 60, hours * speed, radiusKm);
    }

    /// <summary>What ends the mission first: the battery, unless the control or the video link reaches less far than the battery radius.</summary>
    private static RangeLimit? LimitingLink(double? radiusKm, double? controlRangeKm, double? videoRangeKm)
    {
        if (radiusKm is not { } shortest) return null;

        var limit = RangeLimit.Battery;
        if (controlRangeKm is { } control && control < shortest)
        {
            limit = RangeLimit.ControlLink;
            shortest = control;
        }
        if (videoRangeKm is { } video && video < shortest) limit = RangeLimit.VideoLink;
        return limit;
    }

    private static string? Hint(Setup x)
    {
        if (x.Airframe is not { } airframe || x.Battery is not { } battery) return null;

        var span = airframe.WingspanMm is { } w ? $", wingspan {w.ToInvariant("0")} mm" : "";
        var area = airframe.WingAreaDm2 is { } a ? $", wing area {a.ToInvariant("0.0")} dm²" : "";
        var cellsText = x.Cells is { } c ? $", {c}S {battery.Chemistry?.ToString() ?? ""}".TrimEnd() : "";
        return $"Verify motor/prop in a propeller calculator: AUW {x.AuwG.ToInvariant("0")} g{span}{area}{cellsText}";
    }

    /// <summary>
    /// Continuous electrical load of the flight controller, receiver, GPS, VTX and camera from their catalog current draw
    /// at the voltage of the rail they sit on. Servos, motor and ESC are left out (servo current is a stall figure).
    /// </summary>
    private static double AvionicsPowerW(IReadOnlyList<PartQty> parts, int? cells, double? cellV, List<string> assumptions)
    {
        var total = 0.0;
        List<string> missing = [];
        foreach (var part in parts.Where(p => AvionicsTypes.Contains(p.Component.Type) && p.Component.PowerInput != PowerInput.None))
        {
            var voltage = part.Component.PowerInput == PowerInput.BatteryDirect ? cells * cellV : part.Component.PowerInput.BecVolts();
            if (part.Component.CurrentDrawA is { } amps && voltage is { } volts) total += amps * volts * part.Qty;
            else missing.Add(part.Component.Name);
        }
        if (missing.Count > 0)
            assumptions.Add($"Current draw unknown for {string.Join(", ", missing)}: not included in cruise power");
        return total;
    }

    private static double? ControlRangeKm(IReadOnlyList<PartQty> parts, double? controlTxPowerMw, List<string> assumptions)
    {
        var receiver = parts.FirstOfType(ComponentType.Receiver);
        if (receiver is null)
        {
            assumptions.Add("No receiver in parts: control link range not estimated");
            return null;
        }
        if (receiver.FrequencyBand is not { } band)
        {
            assumptions.Add($"{receiver.Name}: frequency band unknown; control link range not estimated");
            return null;
        }

        var sensitivity = receiver.SensitivityDbm ?? LinkBudget.TypicalControlSensitivityDbm(band);
        if (sensitivity is null)
        {
            assumptions.Add($"{receiver.Name}: {band} is not a control band with a known sensitivity; control link range not estimated");
            return null;
        }
        if (receiver.SensitivityDbm is null)
            assumptions.Add($"Receiver sensitivity: typical {sensitivity.Value.ToInvariant("0.#")} dBm for {band} (not from the datasheet)");
        if (controlTxPowerMw is null)
            assumptions.Add($"Transmitter (radio) power {DefaultControlTxPowerMw.ToInvariant("0")} mW assumed; pass controlTxPowerMw to change it");

        return LinkBudget.MaxRangeKm(controlTxPowerMw ?? DefaultControlTxPowerMw, LinkBudget.DefaultAntennaGainDbi,
            receiver.AntennaGainDbi ?? LinkBudget.DefaultAntennaGainDbi, sensitivity.Value, LinkBudget.FrequencyMhz(band), LinkBudget.DefaultFadeMarginDb);
    }

    private static double? VideoRangeKm(IReadOnlyList<PartQty> parts, List<string> assumptions)
    {
        var vtx = parts.FirstOfType(ComponentType.Vtx);
        if (vtx is null)
        {
            assumptions.Add("No video transmitter in parts: video link range not estimated");
            return null;
        }
        if (vtx.OutputPowerMw is not > 0 || vtx.FrequencyBand is not { } band)
        {
            assumptions.Add($"{vtx.Name}: output power or frequency band unknown; video link range not estimated");
            return null;
        }

        var sensitivity = LinkBudget.TypicalVideoSensitivityDbm(band);
        if (sensitivity is null)
        {
            assumptions.Add($"{vtx.Name}: {band} is not a known video band; video link range not estimated");
            return null;
        }
        assumptions.Add($"Video receiver sensitivity: typical {sensitivity.Value.ToInvariant("0.#")} dBm for {band}; goggles and ground receivers vary");

        return LinkBudget.MaxRangeKm(vtx.OutputPowerMw.Value, vtx.AntennaGainDbi ?? LinkBudget.DefaultAntennaGainDbi,
            LinkBudget.DefaultAntennaGainDbi, sensitivity.Value, LinkBudget.FrequencyMhz(band), LinkBudget.DefaultFadeMarginDb);
    }
}
