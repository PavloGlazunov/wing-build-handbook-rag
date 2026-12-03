using System.Globalization;
using System.Text;

namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>
/// Markdown for a <see cref="PropulsionSizing"/>: a summary table, the propeller options and the check of an
/// existing motor. The chat shows it verbatim so the numbers are not retyped by the model. Assumptions and the
/// verification hint are not part of it: they are sentences the model relays in the user's language.
/// </summary>
public static class PropulsionSizingRenderer
{
    private const string Unknown = "n/a";
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    public static string ToMarkdown(this PropulsionSizing sizing)
    {
        var s = sizing.Rounded();
        var sb = new StringBuilder();

        sb.Append("**Propulsion sizing**: AUW ").Append(F(s.AuwG)).Append(" g, ")
          .Append(s.MotorCount == 1 ? "1 motor" : $"{s.MotorCount} motors").Append(", ").Append(s.MissionPreset).AppendLine(" preset");
        sb.AppendLine();
        sb.AppendLine("| Quantity | Value |");
        sb.AppendLine("|---|---|");
        Row(sb, "Air density", $"{s.AirDensityKgM3.ToString("0.000", Ci)} kg/m³");
        if (s.WingAreaDm2 is { } area) Row(sb, "Wing area", $"{F(area)} dm²");
        if (s.RequiredWingAreaDm2 is { } needed) Row(sb, "Wing area for the wanted stall speed", $"{F(needed)} dm²");
        if (s.WingAreaSufficient is { } enough) Row(sb, "Wing is large enough", enough ? "yes" : "no");
        if (s.WingLoadingGdm2 is { } loading) Row(sb, "Wing loading", $"{F(loading)} g/dm²");
        if (s.AspectRatio is { } ar) Row(sb, "Aspect ratio", F(ar));
        if (s.StallSpeedKmh is { } stall) Row(sb, "Stall speed", $"{F(stall)} km/h");
        if (s.TargetSpeedKmh is { } speed) Row(sb, "Flight speed", $"{F(speed)} km/h");
        if (s.PitchSpeedKmh is { } pitchSpeed) Row(sb, "Pitch speed", $"{F(pitchSpeed)} km/h");
        Row(sb, "Static thrust", s.MotorCount == 1 ? $"{F(s.RequiredThrustG)} g" : $"{F(s.RequiredThrustG)} g ({F(s.RequiredThrustPerMotorG)} g per motor)");
        if (s.AverageCurrentA is { } average) Row(sb, "Average current", $"{F(average)} A");
        if (s.BatteryCapacityMah is { } capacity)
            Row(sb, s.FlightTimeMin is { } minutes ? $"Battery for {F(minutes)} min" : "Battery capacity", $"{F(capacity)} mAh");

        if (s.PropOptions.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("**Propeller options** (per motor, full throttle)");
            sb.AppendLine();
            sb.AppendLine("| Propeller | RPM | Motor KV | Power | Current | ESC |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (var o in s.PropOptions)
                sb.Append("| ").Append(F(o.DiameterIn)).Append('x').Append(F(o.PitchIn))
                  .Append(" | ").Append(F(o.Rpm))
                  .Append(" | ").Append(o.MotorKv is { } kv ? F(kv) : Unknown)
                  .Append(" | ").Append(F(o.ElectricalPowerW)).Append(" W")
                  .Append(" | ").Append(o.MaxCurrentA is { } amps ? $"{F(amps)} A" : Unknown)
                  .Append(" | ").Append(o.EscRatingA is { } esc ? $"≥ {F(esc)} A" : Unknown)
                  .AppendLine(" |");
        }

        if (s.ExistingMotor is { } m)
        {
            sb.AppendLine();
            sb.Append("**Existing motor**: ").Append(m.Motor).AppendLine(" (per motor, full throttle)");
            sb.AppendLine();
            sb.AppendLine("| Quantity | Value | Verdict |");
            sb.AppendLine("|---|---|---|");
            sb.Append("| RPM | ").Append(F(m.LoadedRpm)).AppendLine(" | |");
            sb.Append("| Static thrust | ").Append(F(m.StaticThrustG)).Append(" g")
              .Append(m.DatasheetThrustG is { } sheet ? $" (datasheet {F(sheet)} g)" : "").Append(" | ").Append(m.Thrust).AppendLine(" |");
            sb.Append("| Pitch speed | ").Append(F(m.PitchSpeedKmh)).Append(" km/h | ").Append(m.PitchSpeed).AppendLine(" |");
            sb.Append("| Power | ").Append(F(m.ElectricalPowerW)).AppendLine(" W | |");
            sb.Append("| Current | ").Append(F(m.MaxCurrentA)).Append(" A | ")
              .Append(m.CurrentWithinMotorLimit switch { true => "within the motor's limit", false => "over the motor's limit", null => "motor limit unknown" })
              .AppendLine(" |");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// The sizing with its figures rounded to what the inputs justify (RPM to 10, watts and KV to 1, amps and km/h to
    /// 0.1, ESC up to a whole amp, capacity to 10 mAh), for tool output and display. The engine keeps full precision.
    /// </summary>
    public static PropulsionSizing Rounded(this PropulsionSizing s) => s with
    {
        AuwG = Math.Round(s.AuwG),
        AirDensityKgM3 = Math.Round(s.AirDensityKgM3, 3),
        WingAreaDm2 = R(s.WingAreaDm2, 1),
        RequiredWingAreaDm2 = R(s.RequiredWingAreaDm2, 1),
        WingLoadingGdm2 = R(s.WingLoadingGdm2, 1),
        AspectRatio = R(s.AspectRatio, 1),
        StallSpeedKmh = R(s.StallSpeedKmh, 1),
        TargetSpeedKmh = R(s.TargetSpeedKmh, 1),
        PitchSpeedKmh = R(s.PitchSpeedKmh, 1),
        RequiredThrustG = Math.Round(s.RequiredThrustG),
        RequiredThrustPerMotorG = Math.Round(s.RequiredThrustPerMotorG),
        AverageCurrentA = R(s.AverageCurrentA, 1),
        BatteryCapacityMah = s.BatteryCapacityMah is { } mah ? Math.Round(mah / 10) * 10 : null,
        PropOptions = s.PropOptions.Select(o => o with
        {
            Rpm = Math.Round(o.Rpm / 10) * 10,
            PitchSpeedKmh = Math.Round(o.PitchSpeedKmh, 1),
            StaticThrustG = Math.Round(o.StaticThrustG),
            ShaftPowerW = Math.Round(o.ShaftPowerW),
            ElectricalPowerW = Math.Round(o.ElectricalPowerW),
            MotorKv = R(o.MotorKv, 0),
            MaxCurrentA = R(o.MaxCurrentA, 1),
            EscRatingA = o.EscRatingA is { } esc ? Math.Ceiling(esc) : null,
        }).ToList(),
        ExistingMotor = s.ExistingMotor is { } m
            ? m with
            {
                LoadedRpm = Math.Round(m.LoadedRpm / 10) * 10,
                PitchSpeedKmh = Math.Round(m.PitchSpeedKmh, 1),
                StaticThrustG = Math.Round(m.StaticThrustG),
                ElectricalPowerW = Math.Round(m.ElectricalPowerW),
                MaxCurrentA = Math.Round(m.MaxCurrentA, 1),
            }
            : null,
    };

    private static double? R(double? value, int digits) => value is { } v ? Math.Round(v, digits) : null;

    private static string F(double value) => value.ToString("0.###", Ci);

    private static void Row(StringBuilder sb, string name, string value) => sb.Append("| ").Append(name).Append(" | ").Append(value).AppendLine(" |");
}
