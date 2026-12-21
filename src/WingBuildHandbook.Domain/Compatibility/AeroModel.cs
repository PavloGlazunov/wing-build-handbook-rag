namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>Level-flight state of a wing: lift and drag coefficients, drag force and the aerodynamic power it costs.</summary>
public sealed record AeroPoint(double Cl, double Cd, double DragN, double AeroPowerW, double LiftToDrag);

/// <summary>
/// Drag-polar model of steady level flight: CD = CD0 + CL² / (π·e·AR). Lift equals weight, so CL follows from
/// speed; drag times speed is the power the propeller must deliver. Efficiency of the motor, ESC and propeller
/// is applied by the caller.
/// </summary>
public static class AeroModel
{
    public const double AirDensity = 1.225; // kg/m³ at sea level
    public const double Gravity = 9.81;

    /// <summary>Maximum lift coefficient assumed when the catalog states none.</summary>
    public const double DefaultLiftCoefficient = 1.0;

    public static double LiftCoefficient(double massKg, double speedMs, double wingAreaM2, double airDensity = AirDensity)
    {
        Require(massKg, nameof(massKg));
        Require(speedMs, nameof(speedMs));
        Require(wingAreaM2, nameof(wingAreaM2));
        Require(airDensity, nameof(airDensity));
        return 2 * massKg * Gravity / (airDensity * speedMs * speedMs * wingAreaM2);
    }

    /// <summary>Slowest level-flight speed: lift at the maximum lift coefficient equals weight.</summary>
    public static double StallSpeedMs(double massKg, double wingAreaM2, double clMax, double airDensity = AirDensity)
    {
        Require(massKg, nameof(massKg));
        Require(wingAreaM2, nameof(wingAreaM2));
        Require(clMax, nameof(clMax));
        Require(airDensity, nameof(airDensity));
        return Math.Sqrt(2 * massKg * Gravity / (airDensity * wingAreaM2 * clMax));
    }

    /// <summary>Wing area that gives the wanted stall speed: the stall formula solved for the area.</summary>
    public static double WingAreaForStallM2(double massKg, double stallSpeedMs, double clMax, double airDensity = AirDensity)
    {
        Require(massKg, nameof(massKg));
        Require(stallSpeedMs, nameof(stallSpeedMs));
        Require(clMax, nameof(clMax));
        Require(airDensity, nameof(airDensity));
        return 2 * massKg * Gravity / (airDensity * stallSpeedMs * stallSpeedMs * clMax);
    }

    public static double AspectRatio(double wingspanM, double wingAreaM2)
    {
        Require(wingspanM, nameof(wingspanM));
        Require(wingAreaM2, nameof(wingAreaM2));
        return wingspanM * wingspanM / wingAreaM2;
    }

    public static double DragCoefficient(double cl, double cd0, double aspectRatio, double oswald) =>
        cd0 + cl * cl / (Math.PI * oswald * aspectRatio);

    public static AeroPoint Cruise(double massKg, double speedMs, double wingspanM, double wingAreaM2, double cd0, double oswald,
        double airDensity = AirDensity)
    {
        var cl = LiftCoefficient(massKg, speedMs, wingAreaM2, airDensity);
        var cd = DragCoefficient(cl, cd0, AspectRatio(wingspanM, wingAreaM2), oswald);
        var drag = 0.5 * airDensity * speedMs * speedMs * wingAreaM2 * cd;
        return new AeroPoint(cl, cd, drag, drag * speedMs, cl / cd);
    }

    private static void Require(double value, string name)
    {
        if (value <= 0) throw new ArgumentOutOfRangeException(name, value, "must be positive");
    }
}
