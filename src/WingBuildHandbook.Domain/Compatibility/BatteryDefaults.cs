using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>Battery assumptions the estimator and the propulsion sizer share, so that one change reaches both.</summary>
public static class BatteryDefaults
{
    /// <summary>Share of the pack's energy or capacity a flight may use.</summary>
    public const double UsableFraction = 0.8;

    public const double LiIonNominalCellV = 3.6;
    public const double LiPoNominalCellV = 3.7;

    /// <summary>Nominal cell voltage assumed when the catalog states none: 3.6 V for Li-ion, 3.7 V for anything else.</summary>
    public static double AssumedCellV(Chemistry? chemistry) => chemistry == Chemistry.LiIon ? LiIonNominalCellV : LiPoNominalCellV;
}
