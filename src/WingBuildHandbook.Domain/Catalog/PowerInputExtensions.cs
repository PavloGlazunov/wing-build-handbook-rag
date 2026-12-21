namespace WingBuildHandbook.Domain.Catalog;

public static class PowerInputExtensions
{
    /// <summary>Rail voltage a part takes from a BEC; null for a battery-powered part (the pack voltage varies) and for a part with no power input.</summary>
    public static double? BecVolts(this PowerInput input) => input switch
    {
        PowerInput.Bec5V => 5,
        PowerInput.Bec6V => 6,
        PowerInput.Bec9V => 9,
        PowerInput.Bec12V => 12,
        _ => null,
    };
}
