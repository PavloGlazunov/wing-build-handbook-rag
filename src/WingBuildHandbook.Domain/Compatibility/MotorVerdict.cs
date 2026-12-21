namespace WingBuildHandbook.Domain.Compatibility;

public static class MotorVerdict
{
    /// <summary>A ratio of what the motor gives to what is needed (thrust, pitch speed): 1 or more is fine, 0.8 up to 1 is marginal.</summary>
    public static MotorCheck FromRatio(double ratio) => ratio >= 1.0 ? MotorCheck.Ok : ratio >= 0.8 ? MotorCheck.Marginal : MotorCheck.Insufficient;
}
