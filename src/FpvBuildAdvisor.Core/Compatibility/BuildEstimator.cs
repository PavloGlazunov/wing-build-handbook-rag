using System.Globalization;
using FpvBuildAdvisor.Core.Catalog;

namespace FpvBuildAdvisor.Core.Compatibility;

/// <summary>
/// First-order fixed-wing performance estimate from catalog data: wing loading → stall speed,
/// mission preset → cruise speed / thrust / power, battery energy → endurance and still-air range.
/// </summary>
public static class BuildEstimator
{
    private const double AirDensity = 1.225; // kg/m³ at sea level
    private const double Gravity = 9.81;
    private const double UsableEnergyFraction = 0.8;
    private const double DefaultCl = 1.0;

    public static BuildEstimate Estimate(IReadOnlyList<PartQty> parts, double payloadG = 0, MissionPreset? preset = null, double? cruiseSpeedKmh = null)
    {
        var assumptions = new List<string>();
        var ci = CultureInfo.InvariantCulture;

        var unknownWeight = parts.Where(p => p.Component.WeightGrams is null).Select(p => p.Component.Name).ToList();
        if (unknownWeight.Count > 0) assumptions.Add($"Weight unknown for {string.Join(", ", unknownWeight)}; excluded from all-up weight");
        var auwG = parts.Sum(p => (p.Component.WeightGrams ?? 0) * p.Qty) + payloadG;
        if (payloadG > 0) assumptions.Add($"Payload {payloadG.ToString("0", ci)} g included in all-up weight");
        var auwKg = auwG / 1000.0;

        var airframe = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Airframe)?.Component;
        var battery = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Battery)?.Component;
        var motor = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Motor);

        var resolvedPreset = preset ?? airframe?.MissionPreset;
        if (resolvedPreset is null)
        {
            resolvedPreset = MissionPresets.Default;
            assumptions.Add($"No mission preset given; assuming {MissionPresets.Default}");
        }
        var k = MissionPresets.Get(resolvedPreset.Value);

        double? payloadMargin = null, wingLoading = null, stall = null, cruise = null, thrust = null, power = null;
        var motorCheck = MotorCheck.Unknown;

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
                var stallMs = Math.Sqrt(2 * auwKg * Gravity / (AirDensity * (areaDm2 / 100.0) * cl));
                stall = stallMs * 3.6;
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
            power = k.WattsPerKg * auwKg;
            assumptions.Add($"{resolvedPreset} preset: thrust/weight {k.ThrustToWeight.ToString("0.##", ci)}, cruise power {k.WattsPerKg.ToString("0", ci)} W/kg");

            if (motor is null) assumptions.Add("No motor in parts; thrust not checked");
            else if (motor.Component.MaxThrustG is { } maxThrust)
            {
                var ratio = maxThrust * motor.Qty / thrust.Value;
                motorCheck = ratio >= 1.0 ? MotorCheck.Ok : ratio >= 0.8 ? MotorCheck.Marginal : MotorCheck.Insufficient;
            }
            else assumptions.Add($"{motor.Component.Name}: maximum thrust unknown");
        }

        double? energyWh = null, cruiseCurrent = null, flightTimeMin = null, rangeKm = null;
        int? cells = battery?.CellsMin ?? battery?.CellsMax;
        if (battery is null)
        {
            assumptions.Add("No battery in parts: energy, endurance and range cannot be estimated");
        }
        else if (battery.CapacityMah is { } mah && cells is { } s)
        {
            var cellV = battery.NominalCellV ?? (battery.Chemistry == Chemistry.LiIon ? 3.6 : 3.7);
            if (battery.NominalCellV is null) assumptions.Add($"Nominal cell voltage unknown; using {cellV.ToString("0.0", ci)} V");
            energyWh = mah / 1000.0 * s * cellV;
            assumptions.Add($"{(UsableEnergyFraction * 100).ToString("0", ci)} % of pack energy treated as usable");

            if (power is { } p && p > 0)
            {
                cruiseCurrent = p / (s * cellV);
                var hours = energyWh.Value * UsableEnergyFraction / p;
                flightTimeMin = hours * 60;
                if (cruise is { } c)
                {
                    rangeKm = hours * c;
                    assumptions.Add("Range is still-air, out-and-back not accounted for");
                }
            }
        }
        else
        {
            assumptions.Add($"{battery.Name}: capacity or cell count unknown; energy not estimated");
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
            energyWh, flightTimeMin, rangeKm, motorCheck, assumptions, hint);
    }
}
