using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>What the caller states outright for a sizing; every null is filled from the catalog parts, or stays unknown.</summary>
public sealed record PropulsionOverrides(
    double? AuwG = null,
    double? PayloadG = null,
    double? WingAreaDm2 = null,
    double? WingspanMm = null,
    double? Cl = null,
    double? TargetStallKmh = null,
    int? Cells = null,
    int? MotorCount = null,
    MissionPreset? Preset = null,
    double? TargetSpeedKmh = null,
    double? MaxPropDiameterIn = null,
    double? FlightTimeMin = null,
    double? TemperatureC = null,
    double? AltitudeM = null);

/// <summary>
/// Builds a <see cref="PropulsionRequest"/> from catalog parts: explicit numbers win; what the caller leaves out comes from
/// the parts: weights, the airframe's wing, the battery's cells, the motor's quantity, KV and propeller.
/// </summary>
public static class PropulsionRequestFactory
{
    /// <exception cref="ArgumentException">The all-up weight is unknown: it was not given and a part that carries most of it has no weight.</exception>
    public static (PropulsionRequest Request, IReadOnlyList<string> Notes) FromParts(IReadOnlyList<PartQty> parts, PropulsionOverrides given)
    {
        var airframe = parts.FirstOfType(ComponentType.Airframe);
        var battery = parts.FirstOfType(ComponentType.Battery);
        var motor = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Motor);

        // The airframe, battery and motors carry most of the weight: without one of them the sum is far too light, and the
        // tables would look precise while sizing a different airplane. Small parts without a weight only add an assumption.
        if (given.AuwG is null && parts.FirstOrDefault(p => p.Component.WeightGrams is null &&
                p.Component.Type is ComponentType.Airframe or ComponentType.Battery or ComponentType.Motor) is { } heavy)
            throw new ArgumentException($"the weight of {heavy.Component.Name} is not in the catalog, so the all-up weight is unknown; " +
                                        "ask the user for the all-up weight and pass it as auwG");

        var partsWeightG = parts.Sum(p => (p.Component.WeightGrams ?? 0) * p.Qty);
        var auwG = given.AuwG ?? partsWeightG + (given.PayloadG ?? 0);
        if (auwG <= 0)
            throw new ArgumentException("all-up weight unknown: pass auwG, or parts whose weights are in the catalog");

        var request = new PropulsionRequest(
            AuwG: auwG,
            WingAreaDm2: given.WingAreaDm2 ?? airframe?.WingAreaDm2,
            WingspanMm: given.WingspanMm ?? airframe?.WingspanMm,
            Cl: given.Cl ?? airframe?.LiftCoefficientCl,
            TargetStallKmh: given.TargetStallKmh,
            Cells: given.Cells ?? battery?.CellsMin ?? battery?.CellsMax,
            CellV: battery is null ? null : battery.NominalCellV ?? (battery.Chemistry == Chemistry.LiIon ? BatteryDefaults.LiIonNominalCellV : null),
            MotorCount: given.MotorCount ?? motor?.Qty ?? 1,
            Preset: given.Preset ?? airframe?.MissionPreset,
            TargetSpeedKmh: given.TargetSpeedKmh,
            MaxPropDiameterIn: given.MaxPropDiameterIn,
            FlightTimeMin: given.FlightTimeMin,
            TemperatureC: given.TemperatureC,
            AltitudeM: given.AltitudeM,
            Motor: motor?.Component is { } m ? new ExistingMotor(m.Name, m.Kv, m.PropDiameterIn, m.PropPitchIn, m.MaxCurrentA, m.MaxThrustG) : null);

        List<string> notes = [];
        var unknownWeight = given.AuwG is null
            ? parts.Where(p => p.Component.WeightGrams is null).Select(p => p.Component.Name).ToList()
            : [];
        if (unknownWeight.Count > 0) notes.Add($"Weight unknown for {string.Join(", ", unknownWeight)}; excluded from all-up weight");
        if (given.Cells is null && battery is { CellsMin: { } min, CellsMax: { } max } && min != max)
            notes.Add($"Cell count taken as the battery's minimum, {min}S of {min}–{max}S; pass cells to change it");
        return (request, notes);
    }
}
