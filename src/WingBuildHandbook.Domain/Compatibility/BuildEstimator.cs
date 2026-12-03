using System.Globalization;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>
/// First-order fixed-wing performance estimate from catalog data: wing loading → stall speed, mission preset →
/// cruise speed and static thrust, drag polar (or the preset W/kg when the geometry is unknown) → cruise power,
/// battery energy → endurance, wind and reserve → out-and-back radius, link budgets → control and video range.
/// </summary>
public static class BuildEstimator
{
    private const double UsableEnergyFraction = 0.8;
    private const double DefaultCl = 1.0;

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

        var assumptions = new List<string>();
        var ci = CultureInfo.InvariantCulture;

        var airDensity = Atmosphere.Density(temperatureC, altitudeM);
        if (Atmosphere.Describe(airDensity, temperatureC, altitudeM) is { } air) assumptions.Add(air);

        var unknownWeight = parts.Where(p => p.Component.WeightGrams is null).Select(p => p.Component.Name).ToList();
        if (unknownWeight.Count > 0) assumptions.Add($"Weight unknown for {string.Join(", ", unknownWeight)}; excluded from all-up weight");
        var auwG = parts.Sum(p => (p.Component.WeightGrams ?? 0) * p.Qty) + payloadG;
        if (payloadG > 0) assumptions.Add($"Payload {payloadG.ToString("0", ci)} g included in all-up weight");
        var auwKg = auwG / 1000.0;

        var airframe = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Airframe)?.Component;
        var battery = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Battery)?.Component;
        var motor = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Motor);

        int? cells = battery?.CellsMin ?? battery?.CellsMax;
        double? cellV = battery is null ? null : battery.NominalCellV ?? (battery.Chemistry == Chemistry.LiIon ? 3.6 : 3.7);

        var resolvedPreset = preset ?? airframe?.MissionPreset;
        if (resolvedPreset is null)
        {
            resolvedPreset = MissionPresets.Default;
            assumptions.Add($"No mission preset given; assuming {MissionPresets.Default}");
        }
        var k = MissionPresets.Get(resolvedPreset.Value);

        double? payloadMargin = null, wingLoading = null, stall = null, cruise = null, thrust = null, power = null, liftToDrag = null, avionicsW = null;
        var motorCheck = MotorCheck.Unknown;
        var modelUsed = PowerModel.Preset;

        if (airframe is null)
        {
            assumptions.Add("No airframe in parts: stall/cruise speed, thrust, power and range cannot be estimated");
        }
        else if (auwG <= 0)
        {
            assumptions.Add("All-up weight is zero (no part weights known): speeds, thrust, power and range cannot be estimated");
            if (airframe.MaxTakeoffWeightG is { } mtowOnly) payloadMargin = mtowOnly;
        }
        else
        {
            if (airframe.MaxTakeoffWeightG is { } mtow) payloadMargin = mtow - auwG;
            else assumptions.Add($"{airframe.Name}: maximum take-off weight unknown");

            if (airframe.WingAreaDm2 is { } areaDm2 && areaDm2 > 0)
            {
                var cl = airframe.LiftCoefficientCl ?? DefaultCl;
                if (airframe.LiftCoefficientCl is null) assumptions.Add($"Lift coefficient unknown; using Cl = {DefaultCl}");
                wingLoading = auwG / areaDm2;
                stall = AeroModel.StallSpeedMs(auwKg, areaDm2 / 100.0, cl, airDensity) * 3.6;
            }
            else
            {
                assumptions.Add($"{airframe.Name}: wing area unknown; stall speed not estimated");
            }

            if (cruiseSpeedKmh is { } explicitCruise)
            {
                cruise = explicitCruise;
                assumptions.Add($"Cruise speed {explicitCruise.ToString("0.#", ci)} km/h taken from the request");
            }
            else if (stall is { } s)
            {
                cruise = s * k.CruiseOverStall;
                assumptions.Add($"Cruise speed = {k.CruiseOverStall.ToString("0.#", ci)} × stall speed ({resolvedPreset} preset)");
            }

            thrust = k.ThrustToWeight * auwG;
            var presetPowerW = k.WattsPerKg * auwKg;

            var polarPossible = airframe is { WingspanMm: > 0, WingAreaDm2: > 0 } && cruise is > 0;
            if (powerModel != PowerModel.Preset && polarPossible)
            {
                modelUsed = PowerModel.Polar;
                var cd0 = airframe.Cd0 ?? DefaultCd0;
                var spanM = airframe.WingspanMm!.Value / 1000.0;
                var areaM2 = airframe.WingAreaDm2!.Value / 100.0;
                var point = AeroModel.Cruise(auwKg, cruise!.Value / 3.6, spanM, areaM2, cd0, OswaldEfficiency, airDensity);
                liftToDrag = point.LiftToDrag;
                avionicsW = AvionicsPowerW(parts, cells, cellV, assumptions);
                power = point.AeroPowerW / PropulsionEfficiency + avionicsW;

                var cd0Source = airframe.Cd0 is null ? "default, none in the catalog" : "from the catalog";
                assumptions.Add($"Cruise power from the drag polar: CD0 {cd0.ToString("0.0##", ci)} ({cd0Source}), Oswald e {OswaldEfficiency.ToString("0.00", ci)}, " +
                                $"aspect ratio {AeroModel.AspectRatio(spanM, areaM2).ToString("0.0", ci)}, L/D {point.LiftToDrag.ToString("0.0", ci)}, " +
                                $"propulsion efficiency {(PropulsionEfficiency * 100).ToString("0", ci)} %, plus {avionicsW.Value.ToString("0.0", ci)} W of avionics");
                assumptions.Add($"{resolvedPreset} preset: thrust/weight {k.ThrustToWeight.ToString("0.##", ci)}");
                if (power < 0.5 * presetPowerW)
                    assumptions.Add($"The polar gives {power.Value.ToString("0", ci)} W, under half of the {resolvedPreset} preset's {presetPowerW.ToString("0", ci)} W; " +
                                    "fuselage, antennas and rough finish usually cost more, so treat endurance and range as optimistic");
            }
            else
            {
                power = presetPowerW;
                if (powerModel != PowerModel.Preset)
                    assumptions.Add("Wingspan, wing area or cruise speed unknown: cruise power taken from the mission preset instead of the drag polar");
                assumptions.Add($"{resolvedPreset} preset: thrust/weight {k.ThrustToWeight.ToString("0.##", ci)}, cruise power {k.WattsPerKg.ToString("0", ci)} W/kg");
            }

            if (motor is null) assumptions.Add("No motor in parts; thrust not checked");
            else if (motor.Component.MaxThrustG is { } maxThrust)
            {
                var ratio = maxThrust * motor.Qty / thrust.Value;
                motorCheck = ratio >= 1.0 ? MotorCheck.Ok : ratio >= 0.8 ? MotorCheck.Marginal : MotorCheck.Insufficient;
            }
            else assumptions.Add($"{motor.Component.Name}: maximum thrust unknown");
        }

        double? energyWh = null, cruiseCurrent = null, flightTimeMin = null, rangeKm = null, radiusKm = null;
        if (battery is null)
        {
            assumptions.Add("No battery in parts: energy, endurance and range cannot be estimated");
        }
        else if (battery.CapacityMah is { } mah && cells is { } s && cellV is { } v)
        {
            if (battery.NominalCellV is null) assumptions.Add($"Nominal cell voltage unknown; using {v.ToString("0.0", ci)} V");
            energyWh = mah / 1000.0 * s * v;
            assumptions.Add($"{(UsableEnergyFraction * 100).ToString("0", ci)} % of pack energy treated as usable");

            if (power is { } p && p > 0)
            {
                cruiseCurrent = p / (s * v);
                var hours = energyWh.Value * UsableEnergyFraction / p;
                flightTimeMin = hours * 60;
                if (cruise is { } c)
                {
                    rangeKm = hours * c;
                    assumptions.Add("Range is still-air one-way flight on the usable energy; see the radius for a trip that returns");

                    radiusKm = RoundTrip.RadiusKm(hours, c, windKmh, RoundTrip.DefaultReserveFraction);
                    assumptions.Add(radiusKm is null
                        ? $"A {windKmh.ToString("0.#", ci)} km/h wind is not below the airspeed {c.ToString("0.#", ci)} km/h: no return trip is possible"
                        : $"Radius assumes a {windKmh.ToString("0.#", ci)} km/h wind (headwind on the way out, tailwind back) and keeps " +
                          $"{(RoundTrip.DefaultReserveFraction * 100).ToString("0", ci)} % of the endurance in reserve; take-off and climb energy are not included");
                }
            }
        }
        else
        {
            assumptions.Add($"{battery.Name}: capacity or cell count unknown; energy not estimated");
        }

        var controlRangeKm = ControlRangeKm(parts, controlTxPowerMw, assumptions);
        var videoRangeKm = VideoRangeKm(parts, assumptions);
        if (controlRangeKm is not null || videoRangeKm is not null)
            assumptions.Add($"Link ranges are free-space line of sight with a {LinkBudget.DefaultFadeMarginDb.ToString("0", ci)} dB fade margin and " +
                            $"{LinkBudget.DefaultAntennaGainDbi.ToString("0", ci)} dBi antennas unless the catalog says otherwise; real range is shorter");

        RangeLimit? limit = null;
        if (radiusKm is { } best)
        {
            limit = RangeLimit.Battery;
            if (controlRangeKm is { } control && control < best) (limit, best) = (RangeLimit.ControlLink, control);
            if (videoRangeKm is { } video && video < best) limit = RangeLimit.VideoLink;
        }

        string? hint = null;
        if (airframe is not null && battery is not null)
        {
            var span = airframe.WingspanMm is { } w ? $", wingspan {w.ToString("0", ci)} mm" : "";
            var area = airframe.WingAreaDm2 is { } a ? $", wing area {a.ToString("0.0", ci)} dm²" : "";
            var cellsText = cells is { } c ? $", {c}S {battery.Chemistry?.ToString() ?? ""}".TrimEnd() : "";
            hint = $"Verify motor/prop in a propeller calculator: AUW {auwG.ToString("0", ci)} g{span}{area}{cellsText}";
        }

        return new BuildEstimate(auwG, payloadMargin, wingLoading, stall, cruise, thrust, power, cruiseCurrent,
            energyWh, flightTimeMin, rangeKm, motorCheck, assumptions, hint,
            modelUsed, liftToDrag, avionicsW, windKmh, radiusKm, controlRangeKm, videoRangeKm, limit, airDensity);
    }

    /// <summary>
    /// Continuous electrical load of the flight controller, receiver, GPS, VTX and camera from their catalog current draw
    /// at the voltage of the rail they sit on. Servos, motor and ESC are left out (servo current is a stall figure).
    /// </summary>
    private static double AvionicsPowerW(IReadOnlyList<PartQty> parts, int? cells, double? cellV, List<string> assumptions)
    {
        var total = 0.0;
        var missing = new List<string>();
        foreach (var part in parts.Where(p => AvionicsTypes.Contains(p.Component.Type) && p.Component.PowerInput != PowerInput.None))
        {
            var voltage = part.Component.PowerInput switch
            {
                PowerInput.Bec5V => 5.0,
                PowerInput.Bec6V => 6.0,
                PowerInput.Bec9V => 9.0,
                PowerInput.Bec12V => 12.0,
                PowerInput.BatteryDirect => cells * cellV,
                _ => null,
            };
            if (part.Component.CurrentDrawA is { } amps && voltage is { } volts) total += amps * volts * part.Qty;
            else missing.Add(part.Component.Name);
        }
        if (missing.Count > 0)
            assumptions.Add($"Current draw unknown for {string.Join(", ", missing)}: not included in cruise power");
        return total;
    }

    private static double? ControlRangeKm(IReadOnlyList<PartQty> parts, double? controlTxPowerMw, List<string> assumptions)
    {
        var ci = CultureInfo.InvariantCulture;
        var receiver = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Receiver)?.Component;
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
            assumptions.Add($"Receiver sensitivity: typical {sensitivity.Value.ToString("0.#", ci)} dBm for {band} (not from the datasheet)");
        if (controlTxPowerMw is null)
            assumptions.Add($"Transmitter (radio) power {DefaultControlTxPowerMw.ToString("0", ci)} mW assumed; pass controlTxPowerMw to change it");

        return LinkBudget.MaxRangeKm(controlTxPowerMw ?? DefaultControlTxPowerMw, LinkBudget.DefaultAntennaGainDbi,
            receiver.AntennaGainDbi ?? LinkBudget.DefaultAntennaGainDbi, sensitivity.Value, LinkBudget.FrequencyMhz(band), LinkBudget.DefaultFadeMarginDb);
    }

    private static double? VideoRangeKm(IReadOnlyList<PartQty> parts, List<string> assumptions)
    {
        var ci = CultureInfo.InvariantCulture;
        var vtx = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Vtx)?.Component;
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
        assumptions.Add($"Video receiver sensitivity: typical {sensitivity.Value.ToString("0.#", ci)} dBm for {band}; goggles and ground receivers vary");

        return LinkBudget.MaxRangeKm(vtx.OutputPowerMw.Value, vtx.AntennaGainDbi ?? LinkBudget.DefaultAntennaGainDbi,
            LinkBudget.DefaultAntennaGainDbi, sensitivity.Value, LinkBudget.FrequencyMhz(band), LinkBudget.DefaultFadeMarginDb);
    }
}
